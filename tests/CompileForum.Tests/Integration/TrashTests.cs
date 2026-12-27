using System.Net;
using CompileForum.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Tests.Integration;

/// <summary>已刪除項目：附件移到 WaitToDelete、還原時移回、由管理員永久刪除</summary>
[Collection(ForumFixtures.Name)]
[Trait("Category", "Integration")]
public sealed class TrashTests(ForumFactory factory)
{
    private TestData Data => factory.Data;

    /// <summary>新檔案與舊 upload 資料夾在測試中位於同一層，共用一個 WaitToDelete</summary>
    private string TrashPath => Path.Combine(Path.GetDirectoryName(factory.StoragePath)!, "WaitToDelete");

    [Fact]
    public async Task 刪除帖子_附件移到WaitToDelete_還原後移回並可下載()
    {
        var (_, postId, file) = await CreateReplyWithFileAsync("刪除帖子搬移");
        var leader = await factory.SignInAsync("leader-a");
        var overview = await factory.SignInAsync("overview");

        await leader.PostFormAsync($"/Topics/DeletePost/{postId}");
        AssertLocation(file, inTrash: true);
        Assert.Equal(HttpStatusCode.NotFound, (await leader.GetAsync($"/Files/Download/{file.Id}")).StatusCode);

        await overview.PostFormAsync($"/Trash/RestorePost/{postId}");
        AssertLocation(file, inTrash: false);
        var download = await leader.GetAsync($"/Files/Download/{file.Id}");
        Assert.Equal(TestData.DocxContent("測試.docx"), await download.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task 還原主題_另外刪除的帖子_附件留在WaitToDelete()
    {
        var (topicId, postId, replyFile) = await CreateReplyWithFileAsync("還原主題搬移");
        var openingFile = await factory.WithDbAsync(db => db.Attachments.AsNoTracking().SingleAsync(a => a.Post!.TopicId == topicId && a.PostId != postId));
        var overview = await factory.SignInAsync("overview");

        await overview.PostFormAsync($"/Topics/DeletePost/{postId}");
        await overview.PostFormAsync($"/Topics/Delete/{topicId}");
        AssertLocation(openingFile, inTrash: true);

        await overview.PostFormAsync($"/Trash/RestoreTopic/{topicId}");
        AssertLocation(openingFile, inTrash: false);
        AssertLocation(replyFile, inTrash: true);
    }

    [Fact]
    public async Task 舊附件_刪除與還原_檔名不變()
    {
        const string name = "777_舊附件搬移.docx";
        var original = Path.Combine(factory.LegacyPath, name);
        await File.WriteAllTextAsync(original, "舊檔案");
        var (_, postId, _) = await CreateReplyWithFileAsync("舊附件搬移");
        await factory.WithDbAsync(async db =>
        {
            db.Attachments.Add(new Attachment { PostId = postId, OriginalFileName = "舊附件搬移.docx", RelativePath = name, IsLegacy = true, FileSize = 9, UploadedAt = DateTime.Now });
            return await db.SaveChangesAsync();
        });
        var admin = await factory.SignInAsync("admin");

        await admin.PostFormAsync($"/Topics/DeletePost/{postId}");
        Assert.False(File.Exists(original));
        Assert.True(File.Exists(Path.Combine(TrashPath, name)));

        await admin.PostFormAsync($"/Trash/RestorePost/{postId}");
        Assert.Equal("舊檔案", await File.ReadAllTextAsync(original));
    }

    [Fact]
    public async Task 還原帖子_檔案被占用_不會改變狀態()
    {
        var (_, postId, file) = await CreateReplyWithFileAsync("還原檔案占用");
        var admin = await factory.SignInAsync("admin");
        await admin.PostFormAsync($"/Topics/DeletePost/{postId}");

        await using (File.Open(Path.Combine(TrashPath, file.RelativePath), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await admin.PostFormAsync($"/Trash/RestorePost/{postId}");
        }

        Assert.Contains("還沒有還原", await admin.GetHtmlAsync("/Trash?posts=true"), StringComparison.Ordinal);
        Assert.False(await factory.WithDbAsync(db => db.Posts.AnyAsync(p => p.Id == postId)));
        AssertLocation(file, inTrash: true);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("overview")]
    public async Task 永久刪除主題_資料與檔案全部移除_其他項目不受影響(string userName)
    {
        var target = await CreateReplyWithFileAsync("永久刪除主題 " + userName);
        var kept = await CreateReplyWithFileAsync("保留主題 " + userName);
        var openingFile = await factory.WithDbAsync(db => db.Attachments.AsNoTracking().SingleAsync(a => a.Post!.TopicId == target.TopicId && a.PostId != target.PostId));
        var client = await factory.SignInAsync(userName);
        // 主題裡先另外刪除的帖子也要一起移除
        await client.PostFormAsync($"/Topics/DeletePost/{target.PostId}");
        await client.PostFormAsync($"/Topics/Delete/{target.TopicId}");
        await client.PostFormAsync($"/Topics/Delete/{kept.TopicId}");

        await client.PostFormAsync($"/Trash/PurgeTopic/{target.TopicId}");

        Assert.False(await factory.WithDbAsync(db => db.Topics.IgnoreQueryFilters().AnyAsync(t => t.Id == target.TopicId)));
        Assert.False(await factory.WithDbAsync(db => db.Posts.IgnoreQueryFilters().AnyAsync(p => p.TopicId == target.TopicId)));
        Assert.False(await factory.WithDbAsync(db => db.Attachments.AnyAsync(a => a.Id == target.File.Id || a.Id == openingFile.Id)));
        AssertGone(target.File);
        AssertGone(openingFile);
        Assert.True(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "topic.purged" && a.TargetId == target.TopicId && a.ActorId == Data.Users[userName])));

        AssertLocation(kept.File, inTrash: true);
        await client.PostFormAsync($"/Trash/RestoreTopic/{kept.TopicId}");
        AssertLocation(kept.File, inTrash: false);
    }

    [Fact]
    public async Task 永久刪除帖子_只刪除這則帖子()
    {
        var (topicId, postId, file) = await CreateReplyWithFileAsync("永久刪除帖子");
        var admin = await factory.SignInAsync("admin");
        await admin.PostFormAsync($"/Topics/DeletePost/{postId}");

        await admin.PostFormAsync($"/Trash/PurgePost/{postId}");

        Assert.Equal(1, await factory.WithDbAsync(db => db.Posts.IgnoreQueryFilters().CountAsync(p => p.TopicId == topicId)));
        AssertGone(file);
        Assert.True(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "post.purged" && a.TargetId == postId)));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/Topics/Details/{topicId}")).StatusCode);
    }

    [Fact]
    public async Task 永久刪除_沒有先刪除的項目_不受影響()
    {
        var (topicId, postId, file) = await CreateReplyWithFileAsync("不能直接永久刪除");
        var admin = await factory.SignInAsync("admin");

        await admin.PostFormAsync($"/Trash/PurgeTopic/{topicId}");
        await admin.PostFormAsync($"/Trash/PurgePost/{postId}");

        Assert.Equal(2, await factory.WithDbAsync(db => db.Posts.CountAsync(p => p.TopicId == topicId)));
        AssertLocation(file, inTrash: false);
    }

    [Fact]
    public async Task 永久刪除_檔案被占用_保留資料並說明_可以再按一次()
    {
        var (_, postId, file) = await CreateReplyWithFileAsync("永久刪除檔案占用");
        var admin = await factory.SignInAsync("admin");
        // 檔案使用中，刪除帖子時搬不動，會留在原本的位置
        await using (File.Open(Path.Combine(factory.StoragePath, file.RelativePath), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await admin.PostFormAsync($"/Topics/DeletePost/{postId}");
            AssertLocation(file, inTrash: false);

            await admin.PostFormAsync($"/Trash/PurgePost/{postId}");
            Assert.Contains("有 1 個附件檔案正在使用中", await admin.GetHtmlAsync("/Trash?posts=true"), StringComparison.Ordinal);
            Assert.True(await factory.WithDbAsync(db => db.Posts.IgnoreQueryFilters().AnyAsync(p => p.Id == postId)));
        }

        await admin.PostFormAsync($"/Trash/PurgePost/{postId}");

        Assert.False(await factory.WithDbAsync(db => db.Posts.IgnoreQueryFilters().AnyAsync(p => p.Id == postId)));
        AssertGone(file);
    }

    [Fact]
    public async Task 永久刪除_唯讀的舊附件_也會移除()
    {
        const string name = "778_唯讀舊附件.docx";
        var original = Path.Combine(factory.LegacyPath, name);
        await File.WriteAllTextAsync(original, "舊檔案");
        File.SetAttributes(original, FileAttributes.ReadOnly);
        var (_, postId, _) = await CreateReplyWithFileAsync("唯讀舊附件");
        await factory.WithDbAsync(async db =>
        {
            db.Attachments.Add(new Attachment { PostId = postId, OriginalFileName = "唯讀舊附件.docx", RelativePath = name, IsLegacy = true, FileSize = 9, UploadedAt = DateTime.Now });
            return await db.SaveChangesAsync();
        });
        var admin = await factory.SignInAsync("admin");
        await admin.PostFormAsync($"/Topics/DeletePost/{postId}");
        Assert.True(File.Exists(Path.Combine(TrashPath, name)));

        await admin.PostFormAsync($"/Trash/PurgePost/{postId}");

        Assert.False(File.Exists(Path.Combine(TrashPath, name)));
        Assert.False(File.Exists(original));
    }

    [Fact]
    public async Task 永久刪除_檔案索引_只移除這個附件_索引開啟中則不刪除()
    {
        var target = await CreateReplyWithFileAsync("索引刪除");
        var kept = await CreateReplyWithFileAsync("索引保留");
        var index = Path.Combine(factory.StoragePath, Path.GetDirectoryName(target.File.RelativePath)!, "檔案索引.csv");
        var before = await File.ReadAllLinesAsync(index);
        var admin = await factory.SignInAsync("admin");
        await admin.PostFormAsync($"/Topics/DeletePost/{target.PostId}");
        Assert.Equal(before, await File.ReadAllLinesAsync(index));

        await using (File.Open(index, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await admin.PostFormAsync($"/Trash/PurgePost/{target.PostId}");
            AssertLocation(target.File, inTrash: true);
            Assert.True(await factory.WithDbAsync(db => db.Posts.IgnoreQueryFilters().AnyAsync(p => p.Id == target.PostId)));
        }

        await admin.PostFormAsync($"/Trash/PurgePost/{target.PostId}");

        Assert.Equal(before.Where(l => !l.StartsWith($"{target.File.Id},", StringComparison.Ordinal)), await File.ReadAllLinesAsync(index));
        Assert.Contains(before, l => l.StartsWith($"{target.File.Id},", StringComparison.Ordinal));
        Assert.Contains(before, l => l.StartsWith($"{kept.File.Id},", StringComparison.Ordinal));
        Assert.Equal([0xEF, 0xBB, 0xBF], (await File.ReadAllBytesAsync(index))[..3]);
        Assert.False(File.Exists(index + ".tmp"));
        AssertGone(target.File);
    }

    [Fact]
    public async Task 已刪除項目頁_刪除按鈕在還原左邊_並要求確認()
    {
        var (topicId, _, _) = await CreateReplyWithFileAsync("按鈕順序");
        var overview = await factory.SignInAsync("overview");
        await overview.PostFormAsync($"/Topics/Delete/{topicId}");

        var html = await overview.GetHtmlAsync("/Trash");

        var purge = html.IndexOf($"/Trash/PurgeTopic/{topicId}", StringComparison.Ordinal);
        var restore = html.IndexOf($"/Trash/RestoreTopic/{topicId}", StringComparison.Ordinal);
        Assert.True(purge >= 0 && purge < restore, $"刪除 {purge}，還原 {restore}");
        Assert.Contains("data-confirm=\"永久刪除主題\"", html, StringComparison.Ordinal);
    }

    private void AssertGone(Attachment file)
    {
        Assert.False(File.Exists(Path.Combine(TrashPath, file.RelativePath)));
        Assert.False(File.Exists(Path.Combine(factory.StoragePath, file.RelativePath)));
    }

    private void AssertLocation(Attachment file, bool inTrash)
    {
        Assert.Equal(inTrash, File.Exists(Path.Combine(TrashPath, file.RelativePath)));
        Assert.Equal(!inTrash, File.Exists(Path.Combine(factory.StoragePath, file.RelativePath)));
    }

    /// <summary>主文與回覆各有一個附件，回傳回覆的帖子與附件</summary>
    private async Task<(int TopicId, int PostId, Attachment File)> CreateReplyWithFileAsync(string subject)
    {
        var client = await factory.SignInAsync("member-a");
        await client.PostFormAsync("/Topics/Create", ("Input.GroupId", Data.GroupAId), ("Input.Subject", subject), ("Input.AttachmentIds", await client.UploadOkAsync("主文.docx")));
        var topicId = await factory.WithDbAsync(db => db.Topics.Where(t => t.Subject == subject).Select(t => t.Id).SingleAsync());
        var fileId = await client.UploadOkAsync("測試.docx");
        await client.PostFormAsync("/Topics/Reply", ("Reply.TopicId", topicId), ("Reply.Content", "回覆"), ("Reply.AttachmentIds", fileId));
        var file = await factory.WithDbAsync(db => db.Attachments.AsNoTracking().SingleAsync(a => a.Id == fileId));
        return (topicId, file.PostId!.Value, file);
    }
}

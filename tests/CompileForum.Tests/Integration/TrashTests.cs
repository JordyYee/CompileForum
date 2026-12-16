using System.Net;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Services.Discussions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CompileForum.Tests.Integration;

/// <summary>已刪除項目：附件移到 WaitToDelete、還原時移回、滿 6 個月永久刪除</summary>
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
    public async Task 檔案被占用_刪除時先留在原位_之後補搬_還原失敗時不會改變狀態()
    {
        var (_, postId, file) = await CreateReplyWithFileAsync("檔案占用");
        var admin = await factory.SignInAsync("admin");

        await using (File.Open(Path.Combine(factory.StoragePath, file.RelativePath), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await admin.PostFormAsync($"/Topics/DeletePost/{postId}");
            AssertLocation(file, inTrash: false);
        }

        await RunAsync(s => s.MoveRemainingFilesAsync(CancellationToken.None));
        AssertLocation(file, inTrash: true);

        await using (File.Open(Path.Combine(TrashPath, file.RelativePath), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await admin.PostFormAsync($"/Trash/RestorePost/{postId}");
        }

        Assert.Contains("還沒有還原", await admin.GetHtmlAsync("/Trash?posts=true"), StringComparison.Ordinal);
        Assert.False(await factory.WithDbAsync(db => db.Posts.AnyAsync(p => p.Id == postId)));
        AssertLocation(file, inTrash: true);
    }

    [Fact]
    public async Task 保留期滿_主題帖子附件全部永久刪除_未到期的保留()
    {
        var expired = await CreateReplyWithFileAsync("期滿主題");
        var kept = await CreateReplyWithFileAsync("未滿主題");
        var admin = await factory.SignInAsync("admin");
        await admin.PostFormAsync($"/Topics/Delete/{expired.TopicId}");
        await admin.PostFormAsync($"/Topics/Delete/{kept.TopicId}");
        await SetTopicDeletedAtAsync(expired.TopicId, DateTime.Now.AddMonths(-6).AddDays(-3));
        await SetTopicDeletedAtAsync(kept.TopicId, DateTime.Now.AddMonths(-6).AddDays(4));

        await RunAsync(s => s.PurgeExpiredAsync(CancellationToken.None));

        Assert.False(await factory.WithDbAsync(db => db.Topics.IgnoreQueryFilters().AnyAsync(t => t.Id == expired.TopicId)));
        Assert.False(await factory.WithDbAsync(db => db.Posts.IgnoreQueryFilters().AnyAsync(p => p.TopicId == expired.TopicId)));
        Assert.False(await factory.WithDbAsync(db => db.Attachments.AnyAsync(a => a.Id == expired.File.Id)));
        Assert.False(File.Exists(Path.Combine(TrashPath, expired.File.RelativePath)));
        Assert.True(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "topic.purged" && a.TargetId == expired.TopicId)));
        AssertLocation(kept.File, inTrash: true);
        var html = await admin.GetHtmlAsync("/Trash");
        Assert.DoesNotContain("期滿主題", html, StringComparison.Ordinal);
        Assert.Contains("trash-expiring", html, StringComparison.Ordinal);

        await admin.PostFormAsync($"/Trash/RestoreTopic/{kept.TopicId}");
        AssertLocation(kept.File, inTrash: false);
    }

    [Fact]
    public async Task 保留期滿_檔案索引_只移除這個附件_索引開啟中則下次再刪()
    {
        var expired = await CreateReplyWithFileAsync("索引期滿");
        var kept = await CreateReplyWithFileAsync("索引保留");
        var index = Path.Combine(factory.StoragePath, Path.GetDirectoryName(expired.File.RelativePath)!, "檔案索引.csv");
        var before = await File.ReadAllLinesAsync(index);
        var admin = await factory.SignInAsync("admin");
        await admin.PostFormAsync($"/Topics/DeletePost/{expired.PostId}");
        Assert.Equal(before, await File.ReadAllLinesAsync(index));
        await factory.WithDbAsync(db => db.Posts.IgnoreQueryFilters().Where(p => p.Id == expired.PostId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.DeletedAt, DateTime.Now.AddMonths(-7))));

        await using (File.Open(index, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await RunAsync(s => s.PurgeExpiredAsync(CancellationToken.None));
            AssertLocation(expired.File, inTrash: true);
            Assert.True(await factory.WithDbAsync(db => db.Posts.IgnoreQueryFilters().AnyAsync(p => p.Id == expired.PostId)));
        }

        await RunAsync(s => s.PurgeExpiredAsync(CancellationToken.None));

        Assert.Equal(before.Where(l => !l.StartsWith($"{expired.File.Id},", StringComparison.Ordinal)), await File.ReadAllLinesAsync(index));
        Assert.Contains(before, l => l.StartsWith($"{expired.File.Id},", StringComparison.Ordinal));
        Assert.Contains(before, l => l.StartsWith($"{kept.File.Id},", StringComparison.Ordinal));
        Assert.Equal([0xEF, 0xBB, 0xBF], (await File.ReadAllBytesAsync(index))[..3]);
        Assert.False(File.Exists(index + ".tmp"));
        Assert.False(File.Exists(Path.Combine(TrashPath, expired.File.RelativePath)));
    }

    [Fact]
    public async Task 保留期滿_單一帖子_只刪除這則帖子()
    {
        var (topicId, postId, file) = await CreateReplyWithFileAsync("期滿帖子");
        var admin = await factory.SignInAsync("admin");
        await admin.PostFormAsync($"/Topics/DeletePost/{postId}");
        await factory.WithDbAsync(db => db.Posts.IgnoreQueryFilters().Where(p => p.Id == postId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.DeletedAt, DateTime.Now.AddMonths(-7))));

        await RunAsync(s => s.PurgeExpiredAsync(CancellationToken.None));

        Assert.Equal(1, await factory.WithDbAsync(db => db.Posts.IgnoreQueryFilters().CountAsync(p => p.TopicId == topicId)));
        Assert.False(File.Exists(Path.Combine(TrashPath, file.RelativePath)));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/Topics/Details/{topicId}")).StatusCode);
    }

    private void AssertLocation(Attachment file, bool inTrash)
    {
        Assert.Equal(inTrash, File.Exists(Path.Combine(TrashPath, file.RelativePath)));
        Assert.Equal(!inTrash, File.Exists(Path.Combine(factory.StoragePath, file.RelativePath)));
    }

    private async Task RunAsync(Func<TrashCleanupService, Task> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<TrashCleanupService>());
    }

    private Task<int> SetTopicDeletedAtAsync(int topicId, DateTime time) => factory.WithDbAsync(db =>
        db.Topics.IgnoreQueryFilters().Where(t => t.Id == topicId).ExecuteUpdateAsync(s => s.SetProperty(t => t.DeletedAt, time)));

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

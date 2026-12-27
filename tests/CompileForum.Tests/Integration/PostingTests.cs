using System.IO.Compression;
using System.Net;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Tests.Integration;

[Collection(ForumFixtures.Name)]
[Trait("Category", "Integration")]
public sealed class PostingTests(ForumFactory factory)
{
    private TestData Data => factory.Data;

    [Fact]
    public async Task 發新主題_十個附件_全部關聯到同一則帖子且下載檔名完整()
    {
        var client = await factory.SignInAsync("member-a");
        var ids = new List<int>();
        for (var i = 1; i <= 10; i++)
        {
            ids.Add(await client.UploadOkAsync($"T0310_{i:000}_大寶積經-師審確.docx"));
        }

        var topicId = await CreateTopicAsync(client, "T0310大寶積經001 十個附件", [.. ids]);

        var files = await factory.WithDbAsync(db => db.Attachments.Where(a => a.Post!.TopicId == topicId).ToListAsync());
        Assert.Equal(10, files.Count);
        Assert.Single(files.Select(f => f.PostId).Distinct());
        Assert.All(files, f => Assert.DoesNotContain("大寶積經", f.RelativePath, StringComparison.Ordinal));
        var download = await client.GetAsync($"/Files/Download/{ids[0]}");
        Assert.Equal("T0310_001_大寶積經-師審確.docx", download.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition.DispositionType);
        Assert.Equal(TestData.DocxContent("T0310_001_大寶積經-師審確.docx"), await download.Content.ReadAsByteArrayAsync());
        var index = Assert.Single(Directory.GetFiles(factory.StoragePath, "檔案索引.csv", SearchOption.AllDirectories));
        Assert.Contains("T0310_001_大寶積經-師審確.docx", await File.ReadAllTextAsync(index), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 發新主題_超過十個附件_不送出()
    {
        var client = await factory.SignInAsync("member-a");

        var response = await client.PostFormAsync("/Topics/Create",
            [("Input.GroupId", Data.GroupAId), ("Input.Subject", "超過上限"), .. Enumerable.Range(1, 11).Select(i => ("Input.AttachmentIds", (object?)i))]);

        Assert.Contains("一次最多 10 個檔案", await ReadHtmlAsync(response), StringComparison.Ordinal);
        Assert.False(await factory.WithDbAsync(db => db.Topics.AnyAsync(t => t.Subject == "超過上限")));
    }

    [Fact]
    public async Task 發帖_附件合計剛好到上限可以送出_超過則不送出並保留已上傳的檔案()
    {
        // 測試環境：單檔 1 MB、合計 3 MB
        var client = await factory.SignInAsync("member-a");
        var ids = new List<int>();
        for (var i = 1; i <= 3; i++)
        {
            ids.Add(await client.UploadOkAsync($"合計{i}.docx", 1024 * 1024));
        }

        var extra = await client.UploadOkAsync("多一個.docx");
        (string, object?)[] files = [.. ids.Append(extra).Select(id => ("Input.AttachmentIds", (object?)id))];

        var rejected = await client.PostFormAsync("/Topics/Create", [("Input.GroupId", Data.GroupAId), ("Input.Subject", "合計超過"), .. files]);
        var html = await ReadHtmlAsync(rejected);
        Assert.Contains("附件合計超過 3 MB", html, StringComparison.Ordinal);
        Assert.Contains($"data-staged-id=\"{extra}\"", html, StringComparison.Ordinal);
        Assert.False(await factory.WithDbAsync(db => db.Topics.AnyAsync(t => t.Subject == "合計超過")));

        var topicId = await CreateTopicAsync(client, "合計剛好", [.. ids]);
        Assert.Equal(3, await factory.WithDbAsync(db => db.Attachments.CountAsync(a => a.Post!.TopicId == topicId)));
    }

    [Fact]
    public async Task 發新主題_使用別人上傳的檔案_被拒絕()
    {
        var other = await factory.SignInAsync("leader-a");
        var fileId = await other.UploadOkAsync("別人的檔案.docx");
        var client = await factory.SignInAsync("member-a");

        var response = await client.PostFormAsync("/Topics/Create", ("Input.GroupId", Data.GroupAId), ("Input.Subject", "盜用附件"), ("Input.AttachmentIds", fileId));
        var remove = await client.PostFormAsync($"/Uploads/Remove/{fileId}");
        var download = await client.GetAsync($"/Files/Download/{fileId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await factory.WithDbAsync(db => db.Topics.AnyAsync(t => t.Subject == "盜用附件")));
        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
    }

    [Fact]
    public async Task 回覆_其他人變成未讀_自己維持已讀()
    {
        var member = await factory.SignInAsync("member-a");
        var leader = await factory.SignInAsync("leader-a");
        var topicId = await CreateTopicAsync(member, "未讀測試主題");
        await leader.GetHtmlAsync($"/Topics/Details/{topicId}");
        var url = $"/Topics?groupId={Data.GroupAId}&q=未讀測試主題";
        Assert.DoesNotContain("is-unread", await leader.GetHtmlAsync(url), StringComparison.Ordinal);

        var reply = await member.PostFormAsync("/Topics/Reply", ("Reply.TopicId", topicId), ("Reply.Content", "新的回覆"));

        Assert.Matches(@"/Topics/Details/\d+#post-\d+$", reply.Headers.Location!.ToString());
        Assert.Contains("is-unread", await leader.GetHtmlAsync(url), StringComparison.Ordinal);
        Assert.DoesNotContain("is-unread", await member.GetHtmlAsync(url), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 回覆_沒有內容也沒有附件_被拒絕()
    {
        var client = await factory.SignInAsync("member-a");
        var topicId = await CreateTopicAsync(client, "空白回覆測試");

        var response = await client.PostFormAsync("/Topics/Reply", ("Reply.TopicId", topicId), ("Reply.Content", "  "));

        Assert.Contains("請填寫內容，或至少附上一個檔案", await ReadHtmlAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 主題與內容_包含HTML_以文字顯示()
    {
        var client = await factory.SignInAsync("member-a");
        const string payload = "<script>alert(1)</script><img src=x onerror=alert(1)>";
        var topicId = await CreateTopicAsync(client, payload);
        await client.PostFormAsync("/Topics/Reply", ("Reply.TopicId", topicId), ("Reply.Content", payload));

        var raw = await (await client.GetAsync($"/Topics/Details/{topicId}")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("<script>alert", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("<img src=x", raw, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;alert", raw, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("程式.exe", "MZ", "不接受 .exe")]
    [InlineData("假的.docx", "<html>", "檔案內容與副檔名 .docx 不符")]
    [InlineData("沒有副檔名", "abc", "不接受 沒有副檔名")]
    [InlineData("空的.txt", "", "檔案是空的")]
    public async Task 上傳_不合格的檔案_被拒絕並說明原因(string fileName, string content, string expected)
    {
        var client = await factory.SignInAsync("member-a");

        var response = await client.UploadAsync(fileName, System.Text.Encoding.UTF8.GetBytes(content));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains(expected, json.RootElement.GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 上傳_檔名含路徑_只保留檔名()
    {
        var client = await factory.SignInAsync("member-a");

        var id = await client.UploadOkAsync(@"..\..\web.docx");

        var file = await factory.WithDbAsync(db => db.Attachments.SingleAsync(a => a.Id == id));
        Assert.Equal("web.docx", file.OriginalFileName);
        Assert.Matches(@"^\d{4}\\\d{2}\\[0-9a-f]{32}\.docx$", file.RelativePath);
    }

    [Fact]
    public async Task 打包下載_同名附件_不會互相覆蓋()
    {
        var client = await factory.SignInAsync("member-b");

        var bytes = await (await client.GetAsync($"/Files/Zip/{Data.OpeningPostBId}")).Content.ReadAsByteArrayAsync();

        using var archive = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal(["大寶積經校對稿 (2).docx", "大寶積經校對稿.docx"], archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        using var reader = new BinaryReader(archive.GetEntry("大寶積經校對稿 (2).docx")!.Open());
        Assert.Equal(TestData.DocxContent("檔案2"), reader.ReadBytes(100));
    }

    [Fact]
    public async Task 下載_實體檔案不存在_顯示說明並留下紀錄()
    {
        var client = await factory.SignInAsync("member-b");

        var response = await client.GetAsync($"/Files/Download/{Data.MissingFileBId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("檔案不存在，請聯絡管理員", await ReadHtmlAsync(response), StringComparison.Ordinal);
        Assert.True(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "file.missing" && a.TargetId == Data.MissingFileBId)));
    }

    [Fact]
    public async Task 刪除與還原_重新計算回覆數_主文不能單獨刪除_組長不能刪除主題()
    {
        var leader = await factory.SignInAsync("leader-a");
        var admin = await factory.SignInAsync("admin");
        var topicId = await CreateTopicAsync(leader, "刪除還原測試");
        await leader.PostFormAsync("/Topics/Reply", ("Reply.TopicId", topicId), ("Reply.Content", "要刪除的回覆"));
        var posts = await factory.WithDbAsync(db => db.Posts.Where(p => p.TopicId == topicId).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync());

        await leader.PostFormAsync($"/Topics/DeletePost/{posts[0]}");
        Assert.Equal(2, await factory.WithDbAsync(db => db.Posts.CountAsync(p => p.TopicId == topicId)));

        await leader.PostFormAsync($"/Topics/DeletePost/{posts[1]}");
        Assert.True(await factory.WithDbAsync(db => db.Topics.AnyAsync(t => t.Id == topicId && t.ReplyCount == 0 && t.LastReplyById == null)));

        await admin.PostFormAsync($"/Trash/RestorePost/{posts[1]}");
        Assert.True(await factory.WithDbAsync(db => db.Topics.AnyAsync(t => t.Id == topicId && t.ReplyCount == 1 && t.LastReplyById == Data.Users["leader-a"])));

        Assert.Equal(HttpStatusCode.NotFound, (await leader.PostFormAsync($"/Topics/Delete/{topicId}")).StatusCode);
        Assert.DoesNotContain("刪除主題", await leader.GetHtmlAsync($"/Topics/Details/{topicId}"), StringComparison.Ordinal);
        await admin.PostFormAsync($"/Topics/Delete/{topicId}");
        Assert.Equal(HttpStatusCode.NotFound, (await leader.GetAsync($"/Topics/Details/{topicId}")).StatusCode);
        Assert.Contains("刪除還原測試", await admin.GetHtmlAsync("/Trash"), StringComparison.Ordinal);

        await admin.PostFormAsync($"/Trash/RestoreTopic/{topicId}");
        Assert.Equal(HttpStatusCode.OK, (await leader.GetAsync($"/Topics/Details/{topicId}")).StatusCode);
    }

    [Theory]
    [InlineData("time")]
    [InlineData("subject")]
    [InlineData("author")]
    [InlineData("replies")]
    [InlineData("replier")]
    [InlineData("1;drop table Topics")]
    public async Task 主題列表_各種排序與特殊搜尋字元_正常顯示(string sort)
    {
        var client = await factory.SignInAsync("member-b");

        var html = await client.GetHtmlAsync($"/Topics?groupId={Data.GroupBId}&sort={Uri.EscapeDataString(sort)}&q=T0310");
        var wildcard = await client.GetHtmlAsync($"/Topics?groupId={Data.GroupBId}&q=%25%27");

        Assert.Contains("T0310大寶積經042", html, StringComparison.Ordinal);
        Assert.DoesNotContain("T0310大寶積經042", wildcard, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 主題列表_看過主題後返回_不使用瀏覽器暫存且可回到原本的主題()
    {
        var client = await factory.SignInAsync("member-a");
        var topicId = await CreateTopicAsync(client, "返回列表測試");

        var response = await client.GetAsync($"/Topics?groupId={Data.GroupAId}");
        var list = await ReadHtmlAsync(response);
        var details = await client.GetHtmlAsync($"/Topics/Details/{topicId}");

        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Contains($"id=\"topic-{topicId}\"", list, StringComparison.Ordinal);
        Assert.Contains($"/Topics?groupId={Data.GroupAId}#topic-{topicId}", details, StringComparison.Ordinal);
    }

    private static async Task<string> ReadHtmlAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    private async Task<int> CreateTopicAsync(ForumClient client, string subject, params int[] files)
    {
        var response = await client.PostFormAsync("/Topics/Create",
            [("Input.GroupId", Data.GroupAId), ("Input.Subject", subject), ("Input.Content", "內容"), .. files.Select(f => ("Input.AttachmentIds", (object?)f))]);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return int.Parse(response.Headers.Location!.ToString().Split('/')[^1], System.Globalization.CultureInfo.InvariantCulture);
    }
}

using System.Net;
using System.Text.Json;
using CompileForum.Web.Data.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Tests.Integration;

[Collection(ForumFixtures.Name)]
[Trait("Category", "Integration")]
public sealed class BatchUploadTests(ForumFactory factory)
{
    private TestData Data => factory.Data;

    [Theory]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public async Task 功能開關_決定是否顯示入口與能否使用(string setting, bool enabled)
    {
        await using var site = factory.WithWebHostBuilder(b => b.UseSetting("Site:BatchUploadEnabled", setting));
        var client = new ForumClient(site.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false }));
        await client.LoginAsync("member-a", Data.Password);

        // 發新主題的頁面同時有左側選單和主題名稱的說明文字
        foreach (var url in new[] { $"/Topics?groupId={Data.GroupAId}", $"/Topics/Create?groupId={Data.GroupAId}" })
        {
            Assert.Equal(enabled, (await client.GetHtmlAsync(url)).Contains("批次上傳", StringComparison.Ordinal));
        }

        Assert.Equal(enabled ? HttpStatusCode.OK : HttpStatusCode.NotFound, (await client.GetAsync("/Batch")).StatusCode);
        Assert.Equal(enabled ? HttpStatusCode.OK : HttpStatusCode.NotFound, (await client.GetAsync($"/Batch/Topics?groupId={Data.GroupAId}&q=T0310")).StatusCode);
        var match = await client.PostJsonAsync("/Batch/Match", new { groupId = Data.GroupAId, fileNames = new[] { "a.docx" } });
        Assert.Equal(enabled ? HttpStatusCode.OK : HttpStatusCode.NotFound, match.StatusCode);
    }

    [Fact]
    public async Task 比對_各種檔名_回傳對應狀態()
    {
        var client = await factory.SignInAsync("member-b");

        var response = await client.PostJsonAsync("/Batch/Match", new
        {
            groupId = Data.GroupBId,
            fileNames = new[] { "T0310_042_大寶積經-師審確.docx", "T0310_099_大寶積經-師審確.docx", "校對說明.docx" },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.EnumerateArray().ToList();
        Assert.Equal(["matched", "new", "unrecognized"], rows.Select(r => r.GetProperty("status").GetString()));
        Assert.Equal(Data.TopicBId, rows[0].GetProperty("topics")[0].GetProperty("id").GetInt32());
        Assert.Equal("T0310大寶積經099", rows[1].GetProperty("suggestedSubject").GetString());
    }

    [Fact]
    public async Task 送出_同一主題的檔案合併成一則帖子_沒有主題的開新主題()
    {
        var client = await factory.SignInAsync("member-a");
        var existingId = await AddTopicAsync("T0423僧伽吒經001");
        var reply1 = await client.UploadOkAsync("T0423_001_a.docx");
        var reply2 = await client.UploadOkAsync("T0423_001_b.docx");
        var new1 = await client.UploadOkAsync("T0424_004_a.docx");
        var new2 = await client.UploadOkAsync("T0424_004_b.docx");
        var sameSubject = await client.UploadOkAsync("名稱與既有主題相同.docx");

        var response = await client.PostJsonAsync("/Batch/Submit", new
        {
            groupId = Data.GroupAId,
            content = "共用說明",
            items = new object[]
            {
                new { attachmentId = reply1, topicId = existingId },
                new { attachmentId = reply2, topicId = existingId },
                new { attachmentId = new1, subject = "T0424佛說大集會正法經004" },
                new { attachmentId = new2, subject = "T0424佛說大集會正法經004 " },
                new { attachmentId = sameSubject, subject = "T0423僧伽吒經001" },
            },
        });

        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var existing = await FindTopicAsync("T0423僧伽吒經001");
        Assert.Equal(1, existing.ReplyCount);
        var reply = existing.Posts.OrderBy(p => p.Id).Last();
        Assert.Equal([reply1, reply2, sameSubject], reply.Attachments.Select(a => a.Id).Order());
        Assert.Equal("共用說明", reply.Content);
        var created = await FindTopicAsync("T0424佛說大集會正法經004");
        Assert.Equal(("T0424", 4), (created.SutraNo, created.VolumeNo));
        Assert.Equal(2, Assert.Single(created.Posts).Attachments.Count);
    }

    [Fact]
    public async Task 送出_有檔案沒選主題_全部不送出()
    {
        var client = await factory.SignInAsync("member-a");
        var first = await client.UploadOkAsync("a.docx");
        var second = await client.UploadOkAsync("b.docx");

        var response = await client.PostJsonAsync("/Batch/Submit", new
        {
            groupId = Data.GroupAId,
            items = new object[] { new { attachmentId = first, subject = "不完整的批次" }, new { attachmentId = second } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await factory.WithDbAsync(db => db.Topics.AnyAsync(t => t.Subject == "不完整的批次")));
    }

    [Fact]
    public async Task 送出_指定其他組別的主題_被拒絕()
    {
        var client = await factory.SignInAsync("member-a");
        var file = await client.UploadOkAsync("a.docx");

        var response = await client.PostJsonAsync("/Batch/Submit", new { groupId = Data.GroupAId, items = new[] { new { attachmentId = file, topicId = Data.TopicBId } } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(await factory.WithDbAsync(db => db.Attachments.AnyAsync(a => a.Id == file && a.PostId == null)));
    }

    [Fact]
    public async Task 送出_超過十個檔案_全部不送出並說明原因()
    {
        var client = await factory.SignInAsync("member-a");
        var files = new List<int>();
        for (var i = 1; i <= 11; i++)
        {
            files.Add(await client.UploadOkAsync($"批次{i}.docx"));
        }

        var response = await client.PostJsonAsync("/Batch/Submit", new
        {
            groupId = Data.GroupAId,
            items = files.Select(id => new { attachmentId = id, subject = "超過十個的批次" }).ToArray(),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("一次最多 10 個檔案", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(await factory.WithDbAsync(db => db.Topics.AnyAsync(t => t.Subject == "超過十個的批次")));
    }

    [Fact]
    public async Task 送出_合計超過上限_全部不送出並說明原因()
    {
        var client = await factory.SignInAsync("member-a");
        var files = new List<int>();
        for (var i = 1; i <= 4; i++)
        {
            files.Add(await client.UploadOkAsync($"批次合計{i}.docx", 1024 * 1024));
        }

        // 分到不同主題也一樣合併計算
        var response = await client.PostJsonAsync("/Batch/Submit", new
        {
            groupId = Data.GroupAId,
            items = files.Select((id, i) => new { attachmentId = id, subject = $"批次合計超過 {i}" }).ToArray(),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("附件合計超過 3 MB", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(await factory.WithDbAsync(db => db.Topics.AnyAsync(t => t.Subject.StartsWith("批次合計超過"))));
    }

    private Task<int> AddTopicAsync(string subject) => factory.WithDbAsync(async db =>
    {
        var topic = new Topic { GroupId = Data.GroupAId, Subject = subject, SutraNo = "T0423", VolumeNo = 1, CreatedAt = DateTime.Now.AddDays(-1), LastPostAt = DateTime.Now.AddDays(-1) };
        topic.Posts.Add(new Post { Content = "主文", CreatedAt = topic.CreatedAt });
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        return topic.Id;
    });

    private Task<Topic> FindTopicAsync(string subject) =>
        factory.WithDbAsync(db => db.Topics.Include(t => t.Posts).ThenInclude(p => p.Attachments).SingleAsync(t => t.Subject == subject));
}

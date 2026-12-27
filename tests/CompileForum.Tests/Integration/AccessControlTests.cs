using System.Net;
using CompileForum.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Tests.Integration;

/// <summary>規劃第 6 節的權限，以及以其他人的編號存取資料（IDOR）</summary>
[Collection(ForumFixtures.Name)]
[Trait("Category", "Security")]
public sealed class AccessControlTests(ForumFactory factory)
{
    private TestData Data => factory.Data;

    private string[] GroupBPages() =>
    [
        $"/Topics?groupId={Data.GroupBId}", $"/Topics/Details/{Data.TopicBId}", $"/Topics/Create?groupId={Data.GroupBId}",
        $"/Files/Download/{Data.FileBId}", $"/Files/Zip/{Data.OpeningPostBId}", $"/Batch/Topics?groupId={Data.GroupBId}&q=T0310",
        $"/Members?groupId={Data.GroupBId}", $"/MemberAdjust?groupId={Data.GroupBId}", $"/EmailList?groupId={Data.GroupBId}", $"/Members/Details/{Data.Users["member-b"]}",
    ];

    [Theory]
    [InlineData("outsider")]
    [InlineData("member-a")]
    [InlineData("leader-a")]
    public async Task 查看_不屬於自己的組別_一律404(string userName)
    {
        var client = await factory.SignInAsync(userName);

        foreach (var url in GroupBPages())
        {
            var response = await client.GetAsync(url);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{userName} {url} 回應 {response.StatusCode}");
        }
    }

    [Theory]
    [InlineData("outsider")]
    [InlineData("leader-a")]
    [InlineData("member-b")]
    [InlineData("leader-b")]
    public async Task 版務操作_沒有權限_404且資料不變(string userName)
    {
        var client = await factory.SignInAsync(userName);

        HttpResponseMessage[] responses =
        [
            await client.PostFormAsync($"/Topics/Pin/{Data.TopicBId}", ("pinned", "true")),
            await client.PostFormAsync($"/Topics/Delete/{Data.TopicBId}"),
            await client.PostFormAsync($"/Topics/DeletePost/{Data.ReplyPostBId}"),
        ];

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.NotFound, r.StatusCode));
        Assert.True(await factory.WithDbAsync(db => db.Topics.AnyAsync(t => t.Id == Data.TopicBId && t.PinOrder == null)));
        Assert.True(await factory.WithDbAsync(db => db.Posts.AnyAsync(p => p.Id == Data.ReplyPostBId)));
    }

    [Fact]
    public async Task 發帖與批次_不屬於自己的組別_404()
    {
        var client = await factory.SignInAsync("member-a");

        HttpResponseMessage[] responses =
        [
            await client.PostFormAsync("/Topics/Create", ("Input.GroupId", Data.GroupBId), ("Input.Subject", "不應建立")),
            await client.PostFormAsync("/Topics/Reply", ("Reply.TopicId", Data.TopicBId), ("Reply.Content", "不應建立")),
            await client.PostJsonAsync("/Batch/Match", new { groupId = Data.GroupBId, fileNames = new[] { "a.docx" } }),
            await client.PostJsonAsync("/Batch/Submit", new { groupId = Data.GroupBId, items = new[] { new { attachmentId = 1, subject = "不應建立" } } }),
        ];

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.NotFound, r.StatusCode));
        Assert.False(await factory.WithDbAsync(db => db.Topics.AnyAsync(t => t.Subject == "不應建立")));
        Assert.False(await factory.WithDbAsync(db => db.Posts.AnyAsync(p => p.Content == "不應建立")));
    }

    [Theory]
    [InlineData("overview")]
    [InlineData("leader-a")]
    [InlineData("member-a")]
    public async Task 管理功能_不是系統管理員_被拒絕(string userName)
    {
        var client = await factory.SignInAsync(userName);

        foreach (var url in new[] { "/GroupAdmin", "/GroupAdmin/Create", $"/GroupAdmin/Edit/{Data.GroupAId}", $"/Members/Edit/{Data.Users["member-a"]}" })
        {
            var response = await client.GetAsync(url);
            Assert.True(response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location!.ToString().Contains("AccessDenied", StringComparison.Ordinal), $"{url} 回應 {response.StatusCode}");
        }

        var role = await client.PostFormAsync($"/Members/ChangeRole/{Data.Users[userName]}", ("role", "Admin"));
        Assert.Contains("AccessDenied", role.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.NotEqual(SystemRole.Admin, await factory.WithDbAsync(db => db.Users.Where(u => u.UserName == userName).Select(u => u.Role).SingleAsync()));
    }

    [Theory]
    [InlineData("leader-a")]
    [InlineData("member-a")]
    public async Task 已刪除項目_組長與組員_不能查看_還原或永久刪除(string userName)
    {
        var client = await factory.SignInAsync(userName);
        var topicId = await factory.WithDbAsync(async db =>
        {
            var topic = new Topic { GroupId = Data.GroupAId, Subject = "不能還原 " + userName, CreatedById = Data.Users["member-a"], IsDeleted = true };
            db.Topics.Add(topic);
            await db.SaveChangesAsync();
            return topic.Id;
        });

        HttpResponseMessage[] responses =
        [
            await client.GetAsync("/Trash"),
            await client.PostFormAsync($"/Trash/RestoreTopic/{topicId}"),
            await client.PostFormAsync("/Trash/RestorePost/1"),
            await client.PostFormAsync($"/Trash/PurgeTopic/{topicId}"),
            await client.PostFormAsync("/Trash/PurgePost/1"),
        ];

        Assert.All(responses, r => Assert.Contains("AccessDenied", r.Headers.Location!.ToString(), StringComparison.Ordinal));
        Assert.True(await factory.WithDbAsync(db => db.Topics.IgnoreQueryFilters().AnyAsync(t => t.Id == topicId && t.IsDeleted)));
        Assert.DoesNotContain("href=\"/Trash\"", await client.GetHtmlAsync($"/Topics?groupId={Data.GroupAId}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 總覽管理員_可以看所有組別與封存_但不能看成員()
    {
        var client = await factory.SignInAsync("overview");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/Topics/Details/{Data.TopicBId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/Topics?groupId={Data.ArchivedId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Members")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/EmailList")).StatusCode);
    }

    [Fact]
    public async Task 封存的組別_成員看不到_管理員也不能發帖()
    {
        var member = await factory.SignInAsync("member-a");
        var admin = await factory.SignInAsync("admin");

        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/Topics?groupId={Data.ArchivedId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/Topics/Create?groupId={Data.ArchivedId}")).StatusCode);
    }

    [Fact]
    public async Task 組長_看得到自己的組員_但沒有增減權限時不能調整()
    {
        var client = await factory.SignInAsync("leader-b");

        Assert.Contains("姓名member-b", await client.GetHtmlAsync($"/Members?groupId={Data.GroupBId}"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/MemberAdjust")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Invitations")).StatusCode);
        var remove = await client.PostFormAsync("/MemberAdjust/Remove", ("groupId", Data.GroupBId), ("userId", Data.Users["member-b"]));
        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
    }

    [Fact]
    public async Task 編譯組_所有登入者都看得到_一般成員看不到成員清單()
    {
        var client = await factory.SignInAsync("outsider");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/Topics?groupId={Data.RootId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Members?groupId={Data.RootId}")).StatusCode);
    }

    [Fact]
    public async Task 查看成員資料_成員清單遮罩Email_並留下稽核紀錄()
    {
        var client = await factory.SignInAsync("leader-b");
        var memberId = Data.Users["member-b"];

        var list = await client.GetHtmlAsync($"/Members?groupId={Data.GroupBId}");
        var details = await client.GetHtmlAsync($"/Members/Details/{memberId}");

        Assert.DoesNotContain("member-b@example.com", list, StringComparison.Ordinal);
        Assert.Contains("member-b@example.com", details, StringComparison.Ordinal);
        Assert.True(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "member.viewed" && a.TargetId == memberId && a.ActorId == Data.Users["leader-b"])));
    }
}

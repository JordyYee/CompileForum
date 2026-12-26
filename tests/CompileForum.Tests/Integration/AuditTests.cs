using System.Net;
using CompileForum.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Tests.Integration;

/// <summary>稽核紀錄（SEC-LOG-05）：個資查詢、下載、登出與被拒絕的存取</summary>
[Collection(ForumFixtures.Name)]
[Trait("Category", "Security")]
public sealed class AuditTests(ForumFactory factory)
{
    private TestData Data => factory.Data;

    [Fact]
    public async Task 成員清單_查看與搜尋_留下紀錄且不含搜尋的文字()
    {
        var client = await factory.SignInAsync("leader-b");

        var logs = await CaptureAsync("leader-b", async () =>
        {
            await client.GetHtmlAsync($"/Members?groupId={Data.GroupBId}");
            await client.GetHtmlAsync($"/Members?groupId={Data.GroupBId}&q=姓名member-b");
        });

        Assert.Equal(["member.list_viewed", "member.searched"], logs.Select(l => l.Action));
        Assert.All(logs, l => Assert.Equal((nameof(Group), Data.GroupBId, true), (l.TargetType, l.TargetId, l.Succeeded)));
        Assert.All(logs, l => Assert.DoesNotContain("member-b", l.Detail, StringComparison.Ordinal));
    }

    [Fact]
    public async Task 調整成員與未報到成員_查看與搜尋_留下紀錄且不含搜尋的文字()
    {
        var client = await factory.SignInAsync("leader-a");

        var logs = await CaptureAsync("leader-a", async () =>
        {
            await client.GetHtmlAsync($"/MemberAdjust?groupId={Data.GroupAId}");
            var find = await client.PostFormAsync("/MemberAdjust/Find", ("Find.GroupId", Data.GroupAId), ("Find.Keyword", "姓名outsider"));
            Assert.Equal(HttpStatusCode.OK, find.StatusCode);
            await client.GetHtmlAsync("/Invitations");
        });

        Assert.Equal(["member.list_viewed", "member.searched", "member.list_viewed"], logs.Select(l => l.Action));
        Assert.All(logs, l => Assert.DoesNotContain("outsider", l.Detail, StringComparison.Ordinal));
    }

    [Fact]
    public async Task 成員編輯頁_開啟_留下紀錄()
    {
        var client = await factory.SignInAsync("admin");
        var memberId = Data.Users["member-a"];

        var log = Assert.Single(await CaptureAsync("admin", () => client.GetHtmlAsync($"/Members/Edit/{memberId}")));

        Assert.Equal(("member.viewed", nameof(AppUser), memberId), (log.Action, log.TargetType, log.TargetId));
    }

    [Fact]
    public async Task 附件_下載與打包下載_留下紀錄()
    {
        var client = await factory.SignInAsync("member-b");

        var logs = await CaptureAsync("member-b", async () =>
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/Files/Download/{Data.FileBId}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/Files/Zip/{Data.OpeningPostBId}")).StatusCode);
        });

        Assert.Equal(["file.downloaded", "file.zip_downloaded"], logs.Select(l => l.Action));
        Assert.Equal([Data.FileBId, Data.OpeningPostBId], logs.Select(l => l.TargetId!.Value));
        Assert.Contains(Data.FileBId.ToString(System.Globalization.CultureInfo.InvariantCulture), logs[1].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 附件_實體檔案不存在_只記錄遺失_不算下載也不算拒絕()
    {
        var client = await factory.SignInAsync("member-b");

        var logs = await CaptureAsync("member-b", () => client.GetAsync($"/Files/Download/{Data.MissingFileBId}"));

        Assert.Equal("file.missing", Assert.Single(logs).Action);
    }

    [Fact]
    public async Task 登出_留下紀錄()
    {
        var client = await factory.SignInAsync("member-a");

        var logs = await CaptureAsync("member-a", () => client.PostFormAsync("/Account/Logout"));

        Assert.Equal("logout", Assert.Single(logs).Action);
    }

    [Fact]
    public async Task 不屬於自己的組別_留下拒絕紀錄且不含查詢文字()
    {
        var client = await factory.SignInAsync("member-a");

        var logs = await CaptureAsync("member-a", async () =>
        {
            await client.GetAsync($"/Files/Download/{Data.FileBId}");
            await client.GetAsync($"/Members?groupId={Data.GroupBId}&q=姓名member-b");
            await client.PostFormAsync($"/Topics/Delete/{Data.TopicBId}");
        });

        Assert.All(logs, l => Assert.Equal(("access.denied", false), (l.Action, l.Succeeded)));
        Assert.Equal(["Files", "Members", "Topics"], logs.Select(l => l.TargetType));
        Assert.Equal([Data.FileBId, null, Data.TopicBId], logs.Select(l => l.TargetId));
        Assert.Equal($"GET /Members，組別 {Data.GroupBId}", logs[1].Detail);
    }

    [Fact]
    public async Task 管理功能_不是系統管理員_留下拒絕紀錄()
    {
        var client = await factory.SignInAsync("member-a");

        var logs = await CaptureAsync("member-a", async () =>
        {
            await client.GetAsync("/GroupAdmin");
            await client.PostFormAsync($"/Members/ChangeRole/{Data.Users["member-a"]}", ("role", "Admin"));
        });

        Assert.All(logs, l => Assert.Equal(("access.denied", false), (l.Action, l.Succeeded)));
        Assert.Equal(["GET /GroupAdmin", $"POST /Members/ChangeRole/{Data.Users["member-a"]}"], logs.Select(l => l.Detail));
    }

    [Fact]
    public async Task 未登入_網址不存在或需要登入_不寫拒絕紀錄()
    {
        var client = factory.CreateForumClient();
        var before = await factory.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "access.denied"));

        await client.GetAsync($"/Files/Download/{Data.FileBId}");
        await client.GetAsync("/no-such-page");

        Assert.Equal(before, await factory.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "access.denied")));
    }

    /// <summary>執行操作，傳回這段期間該使用者新增的稽核紀錄</summary>
    private async Task<List<AuditLog>> CaptureAsync(string userName, Func<Task> action)
    {
        var last = await factory.WithDbAsync(db => db.AuditLogs.MaxAsync(a => (long?)a.Id)) ?? 0;
        await action();
        var userId = Data.Users[userName];
        return await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.Id > last && a.ActorId == userId).OrderBy(a => a.Id).ToListAsync());
    }
}

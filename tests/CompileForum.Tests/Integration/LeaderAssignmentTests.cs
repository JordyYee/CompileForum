using System.Net;
using CompileForum.Web.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CompileForum.Tests.Integration;

/// <summary>在成員資料頁指定、解除組長職務</summary>
[Collection(ForumFixtures.Name)]
[Trait("Category", "Integration")]
public sealed class LeaderAssignmentTests(ForumFactory factory)
{
    private TestData Data => factory.Data;

    [Fact]
    public async Task 指定組長_取代原組長並自動加入組別_立即取得組長權限()
    {
        var (groupId, oldLeader, _) = await CreateGroupAsync("指定組");
        var user = await AddUserAsync("assign-target");
        var admin = await factory.SignInAsync("admin");
        var target = await factory.SignInAsync("assign-target");
        Assert.DoesNotContain("成員清單", await target.GetHtmlAsync($"/Topics?groupId={Data.RootId}"), StringComparison.Ordinal);

        var response = await AssignAsync(admin, user, groupId, "Leader");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal((user, null), await LeadersAsync(groupId));
        Assert.Equal([oldLeader, user], await MembersAsync(groupId));
        var html = await admin.GetHtmlAsync($"/Members/Details/{user}");
        Assert.Contains("已指定為「指定組」的組長。", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"解除 指定組 的組長\"", html, StringComparison.Ordinal);
        Assert.Contains("姓名assign-target", await target.GetHtmlAsync($"/Members?groupId={groupId}"), StringComparison.Ordinal);
        var log = await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().OrderBy(a => a.Id).LastAsync(a => a.Action == "group.updated"));
        Assert.Equal((Data.Users["admin"], (int?)groupId, $"組長 {user}，副組長 "), (log.ActorId, log.TargetId, log.Detail));
    }

    [Fact]
    public async Task 副組長升為組長_副組長空出來_組長不能直接改成副組長()
    {
        var (groupId, _, deputy) = await CreateGroupAsync("升任組");
        var admin = await factory.SignInAsync("admin");

        await AssignAsync(admin, deputy, groupId, "Leader");
        Assert.Equal((deputy, null), await LeadersAsync(groupId));

        await AssignAsync(admin, deputy, groupId, "Deputy");
        Assert.Equal((deputy, null), await LeadersAsync(groupId));
        Assert.Contains("請先指定其他人當組長", await admin.GetHtmlAsync($"/Members/Details/{deputy}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 解除職務_只清除本人的職務_仍然是組員()
    {
        var (groupId, leader, deputy) = await CreateGroupAsync("解除組");
        var admin = await factory.SignInAsync("admin");

        await admin.PostFormAsync($"/Members/RemoveLeader/{deputy}", ("groupId", groupId));
        Assert.Equal((leader, null), await LeadersAsync(groupId));
        Assert.Contains("已解除「解除組」的組長職務", await admin.GetHtmlAsync($"/Members/Details/{deputy}"), StringComparison.Ordinal);

        // 畫面過期後再按一次，不影響現任組長
        await admin.PostFormAsync($"/Members/RemoveLeader/{deputy}", ("groupId", groupId));
        Assert.Equal((leader, null), await LeadersAsync(groupId));
        Assert.Equal([leader, deputy], await MembersAsync(groupId));
    }

    [Fact]
    public async Task 指定組長_組別封存或成員停權_不變更()
    {
        var (groupId, leader, deputy) = await CreateGroupAsync("不變更組");
        var user = await AddUserAsync("assign-suspended");
        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == user).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, true)));
        var admin = await factory.SignInAsync("admin");

        await AssignAsync(admin, user, groupId, "Leader");
        await AssignAsync(admin, leader, Data.ArchivedId, "Leader");
        var invalid = await AssignAsync(admin, leader, groupId, "9");

        Assert.Equal((leader, deputy), await LeadersAsync(groupId));
        Assert.Equal((null, null), await LeadersAsync(Data.ArchivedId));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.DoesNotContain("組長職務", await admin.GetHtmlAsync($"/Members/Details/{user}"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("overview")]
    [InlineData("leader-a")]
    [InlineData("member-a")]
    public async Task 指定與解除組長_不是系統管理員_被拒絕(string userName)
    {
        var client = await factory.SignInAsync(userName);
        var before = await LeadersAsync(Data.GroupAId);

        HttpResponseMessage[] responses =
        [
            await AssignAsync(client, Data.Users[userName], Data.GroupAId, "Deputy"),
            await client.PostFormAsync($"/Members/RemoveLeader/{Data.Users["leader-a"]}", ("groupId", Data.GroupAId)),
        ];

        Assert.All(responses, r => Assert.Contains("AccessDenied", r.Headers.Location!.ToString(), StringComparison.Ordinal));
        Assert.Equal(before, await LeadersAsync(Data.GroupAId));
        if (userName == "leader-a")
        {
            Assert.DoesNotContain("組長職務", await client.GetHtmlAsync($"/Members/Details/{Data.Users["member-a"]}"), StringComparison.Ordinal);
        }
    }

    private static Task<HttpResponseMessage> AssignAsync(ForumClient client, int userId, int groupId, string position) =>
        client.PostFormAsync($"/Members/AssignLeader/{userId}", ("groupId", groupId), ("position", position));

    private Task<(int?, int?)> LeadersAsync(int groupId) => factory.WithDbAsync(async db =>
    {
        var group = await db.Groups.AsNoTracking().SingleAsync(g => g.Id == groupId);
        return (group.LeaderId, group.DeputyLeaderId);
    });

    private Task<List<int>> MembersAsync(int groupId) =>
        factory.WithDbAsync(db => db.GroupMembers.Where(m => m.GroupId == groupId).Select(m => m.UserId).OrderBy(id => id).ToListAsync());

    private async Task<(int GroupId, int Leader, int Deputy)> CreateGroupAsync(string name)
    {
        var leader = await AddUserAsync(name + "-L");
        var hasDeputy = name != "指定組";
        var deputy = hasDeputy ? await AddUserAsync(name + "-D") : 0;
        var groupId = await factory.WithDbAsync(async db =>
        {
            var group = new Group { Name = name, ParentGroupId = Data.RootId, LeaderId = leader, DeputyLeaderId = hasDeputy ? deputy : null };
            group.Members.Add(new GroupMember { UserId = leader });
            if (hasDeputy)
            {
                group.Members.Add(new GroupMember { UserId = deputy });
            }

            db.Groups.Add(group);
            await db.SaveChangesAsync();
            return group.Id;
        });
        return (groupId, leader, deputy);
    }

    private async Task<int> AddUserAsync(string name)
    {
        using var scope = factory.Services.CreateScope();
        return await Data.AddUserAsync(scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>(), name);
    }
}

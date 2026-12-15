using System.Net;
using CompileForum.Web.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CompileForum.Tests.Integration;

[Collection(ForumFixtures.Name)]
[Trait("Category", "Integration")]
public sealed class MemberAdjustTests(ForumFactory factory)
{
    private TestData Data => factory.Data;

    [Theory]
    [InlineData("姓名find-target-0", 0)]
    [InlineData("FIND-TARGET-1", 1)]
    [InlineData(" NO-2 ", 2)]
    public async Task 找成員_用姓名帳號或會員編號_找到後可以加入組別(string keyword, int index)
    {
        var id = await AddUserAsync($"find-target-{index}", $"NO-{index}");
        var leader = await factory.SignInAsync("leader-a");

        var html = await ReadHtmlAsync(await leader.PostFormAsync("/MemberAdjust/Find", ("Find.GroupId", Data.GroupAId), ("Find.Keyword", keyword)));
        var added = await leader.PostFormAsync("/MemberAdjust/AddExisting", ("groupId", Data.GroupAId), ("userId", id), ("keyword", keyword));

        Assert.Contains($"姓名find-target-{index}", html, StringComparison.Ordinal);
        Assert.Contains("是這位，加入「甲組」", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"find-target-{index}@example.com", html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        Assert.True(await IsInGroupAAsync(id));
        Assert.Contains($"已把「姓名find-target-{index}」加入「甲組」", await leader.GetHtmlAsync($"/MemberAdjust?groupId={Data.GroupAId}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 找成員_找不到_先詢問而不建立()
    {
        var leader = await factory.SignInAsync("leader-a");

        var html = await ReadHtmlAsync(await leader.PostFormAsync("/MemberAdjust/Find", ("Find.GroupId", Data.GroupAId), ("Find.Keyword", "打錯字的人")));
        var partial = await ReadHtmlAsync(await leader.PostFormAsync("/MemberAdjust/Find", ("Find.GroupId", Data.GroupAId), ("Find.Keyword", "姓名member")));

        Assert.Contains("找不到「打錯字的人」", html, StringComparison.Ordinal);
        Assert.Contains("action=\"/MemberAdjust\"", html, StringComparison.Ordinal); // 切換組別時回到列表頁，而不是只接受 POST 的網址
        Assert.Contains("建立新成員並寄出邀請信", html, StringComparison.Ordinal);
        Assert.Contains("找不到「姓名member」", partial, StringComparison.Ordinal);
        Assert.False(await factory.WithDbAsync(db => db.Users.AnyAsync(u => u.DisplayName == "打錯字的人")));
    }

    [Theory]
    [InlineData("姓名member-b", null)]
    [InlineData("member-b", null)]
    [InlineData("姓名member-b", "別的姓名")]
    public async Task 建立新成員_已有相符的人且沒有確認_列出來而不建立(string name, string? confirmedFor)
    {
        var leader = await factory.SignInAsync("leader-a");

        var html = await ReadHtmlAsync(await AddNewAsync(leader, name, "duplicate@example.com", confirmedFor));

        Assert.Contains("請確認是不是同一個人", html, StringComparison.Ordinal);
        Assert.DoesNotContain("member-b@example.com", html, StringComparison.Ordinal);
        Assert.False(await factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == "duplicate@example.com")));
    }

    [Fact]
    public async Task 建立新成員_確認是同名的另一個人_可以建立()
    {
        var leader = await factory.SignInAsync("leader-a");

        var response = await AddNewAsync(leader, "姓名member-b", "same-name@example.com", "姓名member-b");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(await factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == "same-name@example.com" && u.DisplayName == "姓名member-b" && !u.IsRegistered)));
    }

    [Fact]
    public async Task 加入既有成員_關鍵字與成員不符_不加入()
    {
        var leader = await factory.SignInAsync("leader-a");

        await leader.PostFormAsync("/MemberAdjust/AddExisting", ("groupId", Data.GroupAId), ("userId", Data.Users["member-b"]), ("keyword", "隨便填"));

        Assert.False(await IsInGroupAAsync(Data.Users["member-b"]));
    }

    [Theory]
    [InlineData("member-a")]
    [InlineData("leader-b")]
    public async Task 找成員_沒有增減成員的權限_404(string userName)
    {
        var client = await factory.SignInAsync(userName);

        foreach (var groupId in new[] { Data.GroupAId, Data.GroupBId })
        {
            var response = await client.PostFormAsync("/MemberAdjust/Find", ("Find.GroupId", groupId), ("Find.Keyword", "姓名member-a"));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    private static async Task<string> ReadHtmlAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    private Task<HttpResponseMessage> AddNewAsync(ForumClient client, string name, string email, string? confirmedFor) =>
        client.PostFormAsync("/MemberAdjust/Add", ("Input.GroupId", Data.GroupAId), ("Input.Name", name), ("Input.Email", email), ("Input.ConfirmedFor", confirmedFor));

    private Task<bool> IsInGroupAAsync(int userId) =>
        factory.WithDbAsync(db => db.GroupMembers.AnyAsync(m => m.GroupId == Data.GroupAId && m.UserId == userId));

    private async Task<int> AddUserAsync(string name, string memberNo)
    {
        using var scope = factory.Services.CreateScope();
        var id = await Data.AddUserAsync(scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>(), name);
        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.MemberNo, memberNo)));
        return id;
    }
}

using System.Net;
using CompileForum.Web.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CompileForum.Tests.Integration;

/// <summary>舊密碼不符合規則時，登入後提醒修改；新密碼必須符合規則</summary>
[Collection(ForumFixtures.Name)]
[Trait("Category", "Security")]
public sealed class WeakPasswordTests(ForumFactory factory)
{
    private const string Modal = "id=\"weakPasswordModal\"";

    [Fact]
    public async Task 登入_舊密碼太簡單_可以登入並提醒一次_下次登入再提醒()
    {
        await AddLegacyUserAsync("weak-login", "111");
        var client = factory.CreateForumClient();

        var login = await client.LoginAsync("weak-login", "111");

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Contains(Modal, await client.GetHtmlAsync("/Profile"), StringComparison.Ordinal);
        Assert.DoesNotContain(Modal, await client.GetHtmlAsync("/Profile"), StringComparison.Ordinal);
        await client.PostFormAsync("/Account/Logout");
        await client.LoginAsync("weak-login", "111");
        Assert.Contains(Modal, await client.GetHtmlAsync("/Profile"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 登入_密碼符合規則_不提醒() =>
        Assert.DoesNotContain(Modal, await (await factory.SignInAsync("member-a")).GetHtmlAsync("/Profile"), StringComparison.Ordinal);

    [Fact]
    public async Task 修改密碼_新密碼不符合規則_不變更_符合後不再提醒()
    {
        const string strong = "新的密碼-2027";
        await AddLegacyUserAsync("weak-change", "111");
        var client = factory.CreateForumClient();
        await client.LoginAsync("weak-change", "111");
        await client.GetHtmlAsync("/Profile");

        var weak = await ChangeAsync(client, "111", "sutra2027");
        var html = WebUtility.HtmlDecode(await weak.Content.ReadAsStringAsync());
        var changed = await ChangeAsync(client, "111", strong);

        Assert.Equal(HttpStatusCode.OK, weak.StatusCode);
        Assert.Contains("要有中文或英文，而且要有符號", html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
        var again = factory.CreateForumClient();
        Assert.Equal(HttpStatusCode.Redirect, (await again.LoginAsync("weak-change", strong)).StatusCode);
        Assert.DoesNotContain(Modal, await again.GetHtmlAsync("/Profile"), StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> ChangeAsync(ForumClient client, string current, string password) =>
        client.PostFormAsync("/Profile/ChangePassword", ("CurrentPassword", current), ("Password", password), ("ConfirmPassword", password));

    /// <summary>與搬移工具相同，直接存入雜湊值，不檢查密碼規則</summary>
    private async Task AddLegacyUserAsync(string name, string password)
    {
        using var scope = factory.Services.CreateScope();
        var id = await factory.Data.AddUserAsync(scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>(), name);
        await factory.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == id);
            user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, password);
            return await db.SaveChangesAsync();
        });
    }
}

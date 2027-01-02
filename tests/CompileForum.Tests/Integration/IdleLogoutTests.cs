using System.Net;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CompileForum.Tests.Integration;

/// <summary>閒置自動登出的主機端。計時與提醒在 idle.js。</summary>
[Collection(ForumFixtures.Name)]
[Trait("Category", "Security")]
public sealed class IdleLogoutTests(ForumFactory factory)
{
    [Fact]
    public async Task 登入_有效時間比閒置時間多15分鐘_關閉瀏覽器後不保留()
    {
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);

        var response = await factory.CreateForumClient().LoginAsync("member-a", factory.Data.Password);

        Assert.Equal(TimeSpan.FromMinutes(135), options.ExpireTimeSpan);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(options.Cookie.Name + "=", StringComparison.Ordinal));
        Assert.DoesNotContain("expires=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("max-age=", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task 延長登入_已登入回應成功_未登入回應401()
    {
        var client = await factory.SignInAsync("member-a");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/Account/KeepAlive");
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");

        var signedIn = await client.GetAsync("/Account/KeepAlive");
        var anonymous = await factory.CreateForumClient().Http.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, signedIn.StatusCode);
        Assert.True(signedIn.Headers.CacheControl!.NoStore);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task 閒置登出_立即失效_留下原因並在登入頁說明()
    {
        var client = await factory.SignInAsync("member-a");
        Assert.Contains("data-idle-minutes=\"120\"", await client.GetHtmlAsync($"/Topics?groupId={factory.Data.GroupAId}"), StringComparison.Ordinal);

        await client.PostFormAsync("/Account/Logout", ("idle", "true"));

        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Account/KeepAlive")).StatusCode);
        var log = await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().OrderBy(a => a.Id).LastAsync(a => a.Action == "logout"));
        Assert.Equal((factory.Data.Users["member-a"], "閒置自動登出"), (log.ActorId, log.Detail));
        var login = await client.GetHtmlAsync("/Account/Login?idle=true");
        Assert.Contains("因為超過 2 小時沒有操作，已自動登出", login, StringComparison.Ordinal);
        Assert.DoesNotContain("idleModal", login, StringComparison.Ordinal);
        Assert.DoesNotContain("已自動登出", await client.GetHtmlAsync("/Account/Login"), StringComparison.Ordinal);
    }
}

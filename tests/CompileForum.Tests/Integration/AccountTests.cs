using System.Net;
using System.Text.RegularExpressions;
using CompileForum.Web.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CompileForum.Tests.Integration;

[Collection(ForumFixtures.Name)]
[Trait("Category", "Security")]
public sealed partial class AccountTests(ForumFactory factory)
{
    private const string WrongPassword = "wrong-password-123";

    private TestData Data => factory.Data;

    [Fact]
    public async Task 登入_連續錯誤三次_正確密碼也暫停30分鐘且訊息相同()
    {
        await AddUserAsync("lock-test");
        var client = factory.CreateForumClient();
        var wrong = string.Empty;
        for (var i = 0; i < 3; i++)
        {
            Assert.Null(await LockoutEndAsync("lock-test"));
            wrong = await ReadErrorAsync(await client.LoginAsync("lock-test", WrongPassword));
        }

        var minutes = (await LockoutEndAsync("lock-test") - DateTimeOffset.UtcNow)!.Value.TotalMinutes;
        Assert.InRange(minutes, 28, 30);
        Assert.Contains("連續輸入錯誤 3 次，帳號會暫停登入 30 分鐘", wrong, StringComparison.Ordinal);
        var locked = await client.LoginAsync("lock-test", Data.Password);
        var unknown = await client.LoginAsync("no-such-user", WrongPassword);

        Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        Assert.Equal(wrong, await ReadErrorAsync(locked));
        Assert.Equal(wrong, await ReadErrorAsync(unknown));
    }

    private Task<DateTimeOffset?> LockoutEndAsync(string userName) =>
        factory.WithDbAsync(db => db.Users.Where(u => u.UserName == userName).Select(u => u.LockoutEnd).SingleAsync());

    [Fact]
    public async Task 登入_外部返回網址_不會被導向其他網站()
    {
        var client = factory.CreateForumClient();

        var response = await client.PostFormAsync("/Account/Login", ("UserName", "member-a"), ("Password", Data.Password), ("ReturnUrl", "https://evil.example"));

        Assert.Equal("/", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task 忘記密碼_回應不透露帳號是否存在_連結只能使用一次_舊密碼失效()
    {
        await AddUserAsync("reset-test");
        var client = factory.CreateForumClient();
        var found = await client.PostFormAsync("/Account/ForgotPassword", ("UserName", "reset-test"));
        var unknown = await client.PostFormAsync("/Account/ForgotPassword", ("UserName", "no-such-user"));
        Assert.Equal(await found.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
        var link = await LinkFromMailAsync("reset-test@example.com");
        var newPassword = "新的-" + Guid.NewGuid();

        var changed = await SetPasswordAsync(client, link, newPassword);

        Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
        Assert.Contains("連結無法使用", await client.GetHtmlAsync(link), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync("reset-test", Data.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.LoginAsync("reset-test", newPassword)).StatusCode);
    }

    [Fact]
    public async Task 邀請新成員_設定帳號密碼後可以登入並看到組別()
    {
        var leader = await factory.SignInAsync("leader-a");
        var added = await leader.PostFormAsync("/MemberAdjust/Add", ("Input.GroupId", Data.GroupAId), ("Input.Name", "新成員"), ("Input.Email", "invited@example.com"));
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        Assert.Contains("新成員", await leader.GetHtmlAsync("/Invitations"), StringComparison.Ordinal);
        var link = await LinkFromMailAsync("invited@example.com");
        var client = factory.CreateForumClient();

        var taken = await SetPasswordAsync(client, link, Data.Password, "member-a");
        var ok = await SetPasswordAsync(client, link, Data.Password, "新成員帳號");

        Assert.Contains("已經有人使用", WebUtility.HtmlDecode(await taken.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.LoginAsync("新成員帳號", Data.Password)).StatusCode);
        Assert.Contains("甲組", await client.GetHtmlAsync($"/Topics?groupId={Data.GroupAId}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 設定密碼_不符合規則或超過上限被拒絕_符合規則可以登入()
    {
        await AddUserAsync("short-test");
        var client = factory.CreateForumClient();
        await client.PostFormAsync("/Account/ForgotPassword", ("UserName", "short-test"));
        var link = await LinkFromMailAsync("short-test@example.com");

        var tooLong = await SetPasswordAsync(client, link, new string('a', 128) + "-");
        var weak = await SetPasswordAsync(client, link, "sutra2027");
        var ok = await SetPasswordAsync(client, link, "sutra-27");

        Assert.Equal(HttpStatusCode.OK, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, weak.StatusCode);
        Assert.Contains("密碼至少要 8 個字", WebUtility.HtmlDecode(await weak.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.LoginAsync("short-test", "sutra-27")).StatusCode);
    }

    [Fact]
    public async Task 停權_已登入的人立即失去權限並移出組別_復權後沒有組別()
    {
        var id = await AddUserAsync("suspend-test");
        await factory.WithDbAsync(db =>
        {
            db.GroupMembers.Add(new GroupMember { GroupId = Data.GroupAId, UserId = id });
            return db.SaveChangesAsync();
        });
        var user = await factory.SignInAsync("suspend-test");
        var admin = await factory.SignInAsync("admin");

        await admin.PostFormAsync($"/Members/Suspend/{id}");

        var page = await user.GetAsync($"/Topics?groupId={Data.GroupAId}");
        Assert.Contains("AccessDenied", page.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateForumClient().LoginAsync("suspend-test", Data.Password)).StatusCode);

        await admin.PostFormAsync($"/Members/Resume/{id}");
        var again = await factory.SignInAsync("suspend-test");
        Assert.Equal(HttpStatusCode.NotFound, (await again.GetAsync($"/Topics?groupId={Data.GroupAId}")).StatusCode);
    }

    [Fact]
    public async Task 管理員_不能停權或變更自己的角色()
    {
        var admin = await factory.SignInAsync("admin");
        var id = Data.Users["admin"];

        await admin.PostFormAsync($"/Members/Suspend/{id}");
        await admin.PostFormAsync($"/Members/ChangeRole/{id}", ("role", "Member"));

        Assert.True(await factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Id == id && !u.IsSuspended && u.Role == SystemRole.Admin)));
    }

    [Fact]
    public async Task 敏感頁面_沒有近期確認密碼_要求重新輸入()
    {
        var client = await factory.SignInAsync("admin");
        var confirmed = await client.GetAsync("/EmailList");
        var cookies = confirmed.RequestMessage!.Headers.GetValues("Cookie").Single().Split("; ")
            .Where(c => !c.StartsWith("__Host-CompileForum.Confirm", StringComparison.Ordinal));
        using var bare = factory.Server.CreateClient();
        bare.BaseAddress = new Uri("https://localhost");
        bare.DefaultRequestHeaders.Add("Cookie", string.Join("; ", cookies));

        var response = await bare.GetAsync("/EmailList");

        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Contains("ConfirmPassword", response.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 修改密碼_目前密碼錯誤不變更_成功後維持登入()
    {
        await AddUserAsync("change-test");
        var client = await factory.SignInAsync("change-test");
        var newPassword = "新的-" + Guid.NewGuid();

        var wrong = await client.PostFormAsync("/Profile/ChangePassword", ("CurrentPassword", WrongPassword), ("Password", newPassword), ("ConfirmPassword", newPassword));
        var ok = await client.PostFormAsync("/Profile/ChangePassword", ("CurrentPassword", Data.Password), ("Password", newPassword), ("ConfirmPassword", newPassword));

        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Profile")).StatusCode);
    }

    [Fact]
    public async Task 個人資料_稱謂與班別是下拉式選單_選項外的舊值仍保留並選取()
    {
        var id = await AddUserAsync("profile-select-test");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByIdAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            user!.Honorific = "理事長";
            user.ClassName = "增上班";
            await users.UpdateAsync(user);
        }

        var html = WebUtility.HtmlDecode(await (await factory.SignInAsync("profile-select-test")).GetHtmlAsync("/Profile"));

        Assert.Matches("""<select[^>]*name="Input.Honorific"[^>]*>[\s\S]*?<option value="親教師">[\s\S]*?<option(?=[^>]*selected)[^>]*value="理事長"[^>]*>""", html);
        Assert.Matches("""<select[^>]*name="Input.ClassName"[^>]*>[\s\S]*?<option(?=[^>]*selected)[^>]*value="增上班"[^>]*>""", html);
        Assert.DoesNotContain("<datalist id=\"honorificOptions\"", html, StringComparison.Ordinal);
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response) =>
        ErrorPattern().Match(WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync())).Groups[1].Value.Trim();

    private static Task<HttpResponseMessage> SetPasswordAsync(ForumClient client, string link, string password, string? userName = null)
    {
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(link).Query);
        return client.PostFormAsync("/Account/SetPassword",
            ("Input.Id", query["id"]), ("Input.Invite", query["invite"]), ("Input.Token", query["token"]),
            ("Input.UserName", userName), ("Input.Password", password), ("Input.ConfirmPassword", password));
    }

    private async Task<int> AddUserAsync(string name)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await Data.AddUserAsync(scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>(), name);
    }

    private async Task<string> LinkFromMailAsync(string address) =>
        LinkPattern().Match((await factory.Mails.WaitForAsync(address)).Body).Value;

    [GeneratedRegex("validation-summary-errors[^>]*>(.*?)</div>", RegexOptions.Singleline)]
    private static partial Regex ErrorPattern();

    [GeneratedRegex(@"https://localhost/Account/SetPassword\S+")]
    private static partial Regex LinkPattern();
}

using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CompileForum.Web.Controllers;

public sealed class AccountController(AccountService accounts, UserManager<AppUser> users) : Controller
{
    // 匿名：登入頁本身
    [HttpGet, AllowAnonymous]
    public IActionResult Login(string? returnUrl, bool idle)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToLocal(returnUrl);
        }

        ViewData["Idle"] = idle;
        return View(new LoginInput { ReturnUrl = returnUrl });
    }

    // 匿名：登入。有 IP 速率限制與帳號鎖定。
    [HttpPost, AllowAnonymous, EnableRateLimiting(RateLimits.Login)]
    public async Task<IActionResult> Login(LoginInput input)
    {
        if (!ModelState.IsValid)
        {
            return View(input);
        }

        if (await accounts.SignInAsync(input.UserName, input.Password))
        {
            // 只有登入當下知道密碼的內容，資料庫只有無法還原的雜湊值。不寫入資料庫或紀錄，避免留下誰的密碼太弱
            TempData.Remove(ControllerExtensions.WeakPasswordKey);
            if (!PasswordRules.IsStrong(input.Password))
            {
                TempData[ControllerExtensions.WeakPasswordKey] = true;
            }

            return RedirectToLocal(input.ReturnUrl);
        }

        ModelState.AddModelError(string.Empty, $"帳號或密碼不正確。連續輸入錯誤 {LockoutRules.MaxFailures} 次，帳號會暫停登入 {LockoutRules.Minutes} 分鐘。");
        return View(input);
    }

    [HttpPost]
    public async Task<IActionResult> Logout(bool idle)
    {
        await accounts.SignOutAsync(idle);
        return RedirectToAction(nameof(Login));
    }

    /// <summary>正在打字、還沒有送出時由 idle.js 呼叫，讓登入時間延長。不做其他事。</summary>
    [HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult KeepAlive() => NoContent();

    // 匿名：忘記密碼的人還不能登入
    [HttpGet, AllowAnonymous]
    public IActionResult ForgotPassword() => View(new ForgotPasswordInput());

    // 匿名：同上。不論帳號是否存在，回應都相同。
    [HttpPost, AllowAnonymous, EnableRateLimiting(RateLimits.Mail)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordInput input, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(input);
        }

        await accounts.RequestPasswordResetAsync(input.UserName, input.Name, input.Email, ct);
        return View("ForgotPasswordSent");
    }

    // 匿名：從郵件連結進入，以連結中的權杖驗證身分
    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> SetPassword(int id, bool invite, string? token)
    {
        var user = await accounts.FindByLinkAsync(id, invite, token);
        return user is null
            ? View("LinkExpired", invite)
            : View(ToPage(new SetPasswordInput { Id = id, Invite = invite, Token = token! }, user));
    }

    // 匿名：同上，送出時會再驗證一次權杖
    [HttpPost, AllowAnonymous, EnableRateLimiting(RateLimits.Login)]
    public async Task<IActionResult> SetPassword([Bind(Prefix = "Input")] SetPasswordInput input)
    {
        var user = await accounts.FindByLinkAsync(input.Id, input.Invite, input.Token);
        if (user is null)
        {
            return View("LinkExpired", input.Invite);
        }

        var page = ToPage(input, user);
        if (!ModelState.IsValid)
        {
            return View(page);
        }

        var result = await accounts.SetPasswordAsync(user, input.UserName, input.Password);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Error!);
            return View(page);
        }

        this.FlashSuccess("密碼已設定，請使用新密碼登入。");
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult ConfirmPassword(string? returnUrl) => View(new ConfirmPasswordInput { ReturnUrl = returnUrl });

    [HttpPost, EnableRateLimiting(RateLimits.Login)]
    public async Task<IActionResult> ConfirmPassword(ConfirmPasswordInput input)
    {
        if (ModelState.IsValid && await users.GetUserAsync(User) is { } user && await accounts.ConfirmPasswordAsync(user, input.Password))
        {
            return RedirectToLocal(input.ReturnUrl);
        }

        ModelState.AddModelError(string.Empty, "密碼不正確。");
        return View(input);
    }

    // 匿名：停權的帳號被導到這裡時，也要能看到說明
    [HttpGet, AllowAnonymous]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }

    private static SetPasswordPage ToPage(SetPasswordInput input, AppUser user) =>
        new(input, user.DisplayName, user.IsRegistered ? user.UserName : null);

    /// <summary>SEC-IN：只接受站內網址，避免被導向外部網站</summary>
    private IActionResult RedirectToLocal(string? returnUrl) =>
        Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Home");
}

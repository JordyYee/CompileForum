using System.Globalization;
using CompileForum.Web.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CompileForum.Web.Services.Security;

/// <summary>
/// SEC-AUTH-06：敏感操作前需重新輸入密碼。通過後 30 分鐘內不再詢問，剛登入也算通過。
/// 憑證是加密的 Cookie，綁定使用者與 SecurityStamp，改密碼或停權後立即失效。
/// </summary>
public sealed class RecentPasswordService(IDataProtectionProvider provider, IHttpContextAccessor http)
{
    public const string CookieName = "__Host-CompileForum.Confirm";
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(30);
    private readonly ITimeLimitedDataProtector _protector =
        provider.CreateProtector("CompileForum.RecentPassword").ToTimeLimitedDataProtector();

    public void MarkConfirmed(int userId, string securityStamp)
    {
        http.HttpContext!.Response.Cookies.Append(
            CookieName,
            _protector.Protect(BuildPayload(userId, securityStamp), Window),
            new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = Window, IsEssential = true });
    }

    public void Clear() =>
        http.HttpContext!.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, HttpOnly = true, Path = "/" });

    public bool IsConfirmed()
    {
        var context = http.HttpContext!;
        var stamp = context.User.FindFirst(new ClaimsIdentityOptions().SecurityStampClaimType)?.Value;
        if (stamp is null || !context.Request.Cookies.TryGetValue(CookieName, out var cookie))
        {
            return false;
        }

        try
        {
            return _protector.Unprotect(cookie) == BuildPayload(context.User.GetUserId(), stamp);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return false; // 過期或被竄改
        }
    }

    private static string BuildPayload(int userId, string securityStamp) =>
        string.Create(CultureInfo.InvariantCulture, $"{userId}|{securityStamp}");
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireRecentPasswordAttribute : Attribute, IAsyncActionFilter
{
    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        if (http.RequestServices.GetRequiredService<RecentPasswordService>().IsConfirmed())
        {
            return next();
        }

        // 送出表單時逾時：確認密碼後回到該功能的頁面重新操作
        var returnUrl = HttpMethods.IsGet(http.Request.Method)
            ? http.Request.Path + http.Request.QueryString
            : "/" + context.RouteData.Values["controller"];
        context.Result = new RedirectToActionResult("ConfirmPassword", "Account", new { returnUrl });
        return Task.CompletedTask;
    }
}

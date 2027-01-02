using System.Globalization;
using System.Threading.RateLimiting;
using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CompileForum.Web.Infrastructure;

public static class RateLimits
{
    public const string Login = "login";
    public const string Mail = "mail";
    public const string Upload = "upload";
}

/// <summary>
/// 密碼規則。目前不限制最少字數與字元種類，等主管討論後再決定，見 SECURITY_BOUNDARY.md 的 EX-2026-003。
/// 要恢復限制時改 MinLength 與 HelpText 即可，頁面與伺服器檢查會一起生效。
/// </summary>
public static class PasswordRules
{
    public const string HelpText = "可以用一句好記的話。請不要使用其他網站的密碼。";
    public const int MinLength = 1;
    public const int MaxLength = 128;
}

/// <summary>登入、Cookie、速率限制等安全相關的註冊，集中在一處方便審查</summary>
public static class SecurityRegistration
{
    public static IServiceCollection AddForumIdentity(this IServiceCollection services)
    {
        services.AddIdentityCore<AppUser>(o =>
            {
                o.Password.RequiredLength = PasswordRules.MinLength;
                // 不強迫混合大小寫與符號，方便年長的成員使用
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequiredUniqueChars = 1;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.Lockout.AllowedForNewUsers = true;
                o.User.AllowedUserNameCharacters = string.Empty; // 舊帳號包含中文與空白
                o.User.RequireUniqueEmail = false;               // 有成員共用信箱
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders()
            .AddTokenProvider<InviteTokenProvider>(InviteTokenProvider.ProviderName);
        services.Configure<InviteTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromDays(InviteTokenProvider.ValidDays));
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(24));
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(5));

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.Name = "__Host-CompileForum.Auth";
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Lax;
            // 不要改成每次操作都延長：ValidationInterval 從上次延長時起算，太常延長會讓停權、改密碼的檢查不再執行
            o.SlidingExpiration = true;
            o.LoginPath = "/Account/Login";
            o.LogoutPath = "/Account/Logout";
            o.AccessDeniedPath = "/Account/AccessDenied";
            // 背景要求（上傳、批次比對）回傳狀態碼，不轉址到登入頁
            o.Events.OnRedirectToLogin = c => RedirectOrStatus(c.HttpContext, c.RedirectUri, StatusCodes.Status401Unauthorized);
            o.Events.OnRedirectToAccessDenied = async c =>
            {
                await AccessDeniedAuditFilter.WriteAsync(c.HttpContext);
                await RedirectOrStatus(c.HttpContext, c.RedirectUri, StatusCodes.Status403Forbidden);
            };
        });
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<IOptions<SiteOptions>>((o, site) => o.ExpireTimeSpan = site.Value.LoginLifetime);
        services.AddForumAuthorization();
        services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-CSRF-TOKEN";
            o.Cookie.Name = "__Host-CompileForum.Csrf";
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
        });
        return services;
    }

    /// <summary>金鑰保存在資料夾中，網站重新啟動後登入狀態與郵件連結仍然有效</summary>
    public static IServiceCollection AddForumDataProtection(this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
    {
        var keysPath = configuration["DataProtection:KeysPath"];
        if (string.IsNullOrWhiteSpace(keysPath))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException("正式環境必須設定 DataProtection:KeysPath。");
            }

            keysPath = Path.Combine(environment.ContentRootPath, "App_Data", "keys");
        }

        var builder = services.AddDataProtection().SetApplicationName("CompileForum").PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        if (OperatingSystem.IsWindows())
        {
            builder.ProtectKeysWithDpapi(protectToLocalMachine: true);
        }

        return services;
    }

    /// <summary>SEC-AUTH-03：登入與寄信依 IP 限制，上傳依使用者限制</summary>
    public static IServiceCollection AddForumRateLimits(this IServiceCollection services, int loginPermitPerMinute)
    {
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (context, ct) =>
            {
                context.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
                await context.HttpContext.Response.WriteAsync("操作太頻繁，請稍候一分鐘再試。", ct);
            };
            o.AddPolicy(RateLimits.Login, c => PerMinute(ClientIp(c), loginPermitPerMinute));
            o.AddPolicy(RateLimits.Mail, c => PerMinute(ClientIp(c), 5));
            o.AddPolicy(RateLimits.Upload, c => PerMinute(
                c.User.Identity?.IsAuthenticated == true ? c.User.GetUserId().ToString(CultureInfo.InvariantCulture) : ClientIp(c), 300));
        });
        return services;
    }

    private static RateLimitPartition<string> PerMinute(string key, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1) });

    private static string ClientIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static Task RedirectOrStatus(HttpContext context, string redirectUri, int statusCode)
    {
        if (context.Request.Headers.XRequestedWith == "XMLHttpRequest")
        {
            context.Response.StatusCode = statusCode;
        }
        else
        {
            context.Response.Redirect(redirectUri);
        }

        return Task.CompletedTask;
    }
}

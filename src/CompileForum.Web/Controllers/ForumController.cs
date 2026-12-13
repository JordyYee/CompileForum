using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace CompileForum.Web.Controllers;

/// <summary>需要目前登入者權限的控制器共用基底</summary>
public abstract class ForumController(IAccessService accessService) : Controller
{
    protected const int MaxSearchLength = 100;

    /// <summary>授權政策已確認帳號存在且未停權，因此一定有值</summary>
    protected async Task<UserAccess> GetAccessAsync(CancellationToken ct) =>
        await accessService.GetAsync(ct) ?? throw new InvalidOperationException("目前的使用者沒有權限資料。");

    protected static string? Limit(string? text, int maxLength) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Length > maxLength ? text[..maxLength] : text;
}

/// <summary>記住上次瀏覽的組別，登入後直接回到該組。只存組別編號，權限仍由伺服器檢查。</summary>
internal static class LastGroupCookie
{
    private const string Name = "__Host-CompileForum.LastGroup";

    public static void Save(HttpResponse response, int groupId) =>
        response.Cookies.Append(Name, groupId.ToString(System.Globalization.CultureInfo.InvariantCulture), new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            MaxAge = TimeSpan.FromDays(180),
        });

    public static int? Read(HttpRequest request) =>
        int.TryParse(request.Cookies[Name], out var id) ? id : null;
}

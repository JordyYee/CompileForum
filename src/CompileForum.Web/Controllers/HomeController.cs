using System.Diagnostics;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CompileForum.Web.Controllers;

public sealed class HomeController(IAccessService accessService) : ForumController(accessService)
{
    /// <summary>進入上次瀏覽的組別；沒有紀錄時進入編譯組</summary>
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var group = (LastGroupCookie.Read(Request) is { } id ? access.FindGroup(id) : null) ?? (access.Groups.Count > 0 ? access.Groups[0] : null);
        return group is null ? View("NoGroup") : RedirectToAction("Index", "Topics", new { groupId = group.Id });
    }

    // 匿名：未登入時發生錯誤也要能顯示。只顯示追蹤編號，不顯示例外內容（SEC-LOG-01、02）。
    [AllowAnonymous, ResponseCache(NoStore = true)]
    public IActionResult Error() =>
        View("Status", new StatusPage(StatusCodes.Status500InternalServerError, "系統發生錯誤", "請稍後再試。如果持續發生，請把下面的追蹤編號告訴管理員。", Activity.Current?.Id ?? HttpContext.TraceIdentifier));

    // 匿名：同上，顯示 404 等狀態的說明
    [AllowAnonymous, Route("/Home/Status/{code:int}"), ResponseCache(NoStore = true)]
    public IActionResult Status(int code) => View(code switch
    {
        StatusCodes.Status404NotFound => new StatusPage(code, "找不到這個頁面", "內容可能已被刪除，或您沒有查看的權限。", null),
        StatusCodes.Status400BadRequest => new StatusPage(code, "無法處理這個要求", "頁面可能已經過期，請重新整理後再試。", null),
        _ => new StatusPage(code, "無法顯示這個頁面", "請回到首頁再試一次。", null),
    });
}

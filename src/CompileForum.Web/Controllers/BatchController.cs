using CompileForum.Web.Infrastructure;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Discussions;
using CompileForum.Web.Services.Security;
using CompileForum.Web.Services.Sutras;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace CompileForum.Web.Controllers;

/// <summary>批次上傳：比對、搜尋主題、一次送出。檔案本身由 UploadsController 接收。</summary>
public sealed class BatchController(BatchUploadService batch, IAccessService accessService, IOptions<SiteOptions> site) : ForumController(accessService)
{
    /// <summary>功能關閉時整個控制器都回應 404，只藏按鈕的話，知道網址的人仍然可以使用</summary>
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (!site.Value.BatchUploadEnabled)
        {
            context.Result = NotFound();
        }
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? groupId, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var groups = access.Groups.Where(UserAccess.CanPost).ToList();
        return View(new BatchPage(groups, groups.Any(g => g.Id == groupId) ? groupId : null));
    }

    [HttpPost]
    public async Task<IActionResult> Match([FromBody] BatchMatchInput input, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return InvalidInput();
        }

        if (!await CanPostAsync(input.GroupId, ct))
        {
            return NotFound();
        }

        var suggestions = await batch.MatchAsync(input.GroupId, input.FileNames, ct);
        return Json(suggestions.Select(s => new
        {
            status = s.Status switch
            {
                MatchStatus.Matched => "matched",
                MatchStatus.Ambiguous => "ambiguous",
                MatchStatus.NewTopic => "new",
                _ => "unrecognized",
            },
            topics = s.Candidates.Select(c => new { id = c.Id, subject = c.Subject }),
            suggestedSubject = s.SuggestedSubject,
        }));
    }

    [HttpGet]
    public async Task<IActionResult> Topics(int groupId, string? q, CancellationToken ct)
    {
        if (!await CanPostAsync(groupId, ct))
        {
            return NotFound();
        }

        var topics = await batch.SearchTopicsAsync(groupId, Limit(q, MaxSearchLength), ct);
        return Json(topics.Select(t => new { id = t.Id, subject = t.Subject }));
    }

    [HttpPost]
    public async Task<IActionResult> Submit([FromBody] BatchSubmitInput input, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return InvalidInput();
        }

        if (!await CanPostAsync(input.GroupId, ct))
        {
            return NotFound();
        }

        var access = await GetAccessAsync(ct);
        var entries = input.Items.Select(i => new BatchEntry(i.AttachmentId, i.TopicId, i.Subject)).ToList();
        var result = await batch.SubmitAsync(input.GroupId, access.UserId, input.Content, entries, ct);
        if (!result.Succeeded)
        {
            return BadRequest(new { error = result.Error });
        }

        var outcome = result.Value;
        this.FlashSuccess($"已送出 {outcome.FileCount} 個檔案：回覆 {outcome.RepliedCount} 個主題，新增 {outcome.CreatedCount} 個主題。");
        return Json(new { redirect = Url.Action("Index", "Topics", new { groupId = input.GroupId }) });
    }

    private async Task<bool> CanPostAsync(int groupId, CancellationToken ct) =>
        (await GetAccessAsync(ct)).FindGroup(groupId) is { } group && UserAccess.CanPost(group);

    private BadRequestObjectResult InvalidInput() =>
        BadRequest(new { error = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault(m => m.Length > 0) ?? "送出的資料不正確，請重新整理頁面後再試。" });
}

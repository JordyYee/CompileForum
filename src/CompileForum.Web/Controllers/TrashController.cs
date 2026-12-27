using CompileForum.Web.Infrastructure;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Discussions;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CompileForum.Web.Controllers;

/// <summary>查看、還原與永久刪除已刪除的主題、帖子。限系統管理員與總覽管理員。</summary>
[Authorize(Policy = Policies.Restore)]
public sealed class TrashController(ModerationService moderation, TrashPurgeService purge) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(bool posts = false, int page = 1, CancellationToken ct = default) => View(posts
        ? new TrashPage(true, null, await moderation.ListDeletedPostsAsync(page, ct))
        : new TrashPage(false, await moderation.ListDeletedTopicsAsync(page, ct), null));

    [HttpPost]
    public async Task<IActionResult> RestoreTopic(int id, CancellationToken ct)
    {
        this.Flash(await moderation.RestoreTopicAsync(id, ct), "主題已還原。");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> RestorePost(int id, CancellationToken ct)
    {
        this.Flash(await moderation.RestorePostAsync(id, ct), "帖子已還原。");
        return RedirectToAction(nameof(Index), new { posts = true });
    }

    /// <summary>永久刪除，無法還原。刪除後留在同一頁，方便繼續處理。</summary>
    [HttpPost]
    public async Task<IActionResult> PurgeTopic(int id, int page = 1, CancellationToken ct = default)
    {
        this.Flash(await purge.PurgeTopicAsync(id, ct), "主題和附件已永久刪除。");
        return RedirectToAction(nameof(Index), new { page });
    }

    /// <summary>永久刪除，無法還原</summary>
    [HttpPost]
    public async Task<IActionResult> PurgePost(int id, int page = 1, CancellationToken ct = default)
    {
        this.Flash(await purge.PurgePostAsync(id, ct), "帖子和附件已永久刪除。");
        return RedirectToAction(nameof(Index), new { posts = true, page });
    }
}

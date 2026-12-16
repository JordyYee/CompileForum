using CompileForum.Web.Infrastructure;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Discussions;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CompileForum.Web.Controllers;

/// <summary>查看與還原已刪除的主題、帖子。限系統管理員與總覽管理員。</summary>
[Authorize(Policy = Policies.Restore)]
public sealed class TrashController(ModerationService moderation, TimeProvider clock) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(bool posts = false, int page = 1, CancellationToken ct = default) => View(posts
        ? new TrashPage(true, null, await moderation.ListDeletedPostsAsync(page, ct), clock.GetLocalNow().DateTime)
        : new TrashPage(false, await moderation.ListDeletedTopicsAsync(page, ct), null, clock.GetLocalNow().DateTime));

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
}

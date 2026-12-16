using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Discussions;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Controllers;

/// <summary>主題列表、主題內容、發新主題、回覆、置頂與刪除</summary>
public sealed class TopicsController(
    AppDbContext db,
    TopicQueries queries,
    PostingService posting,
    ModerationService moderation,
    IAccessService accessService) : ForumController(accessService)
{
    /// <summary>不讓瀏覽器暫存，按「上一頁」回來時才會顯示最新的已讀狀態</summary>
    [HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Index(int? groupId, string? q, string? sort, int page = 1, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(ct);
        if (groupId is null)
        {
            return RedirectToAction("Index", "Home");
        }

        if (access.FindGroup(groupId.Value) is not { } group)
        {
            return NotFound();
        }

        q = Limit(q, MaxSearchLength);
        sort = TopicQueries.NormalizeSort(sort);
        LastGroupCookie.Save(Response, group.Id);
        var topics = await queries.ListAsync(group.Id, access.UserId, q, sort, page, ct);
        return View(new TopicListPage(group, topics, q, sort, UserAccess.CanPost(group)));
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, int? page, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var (topic, group) = await FindTopicAsync(id, access, ct);
        if (topic is null || group is null)
        {
            return NotFound();
        }

        return View(await BuildDetailsAsync(topic, group, access, page, new ReplyInput { TopicId = id }, ct));
    }

    [HttpGet]
    public async Task<IActionResult> Create(int groupId, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        return access.FindGroup(groupId) is { } group && UserAccess.CanPost(group)
            ? View(new CreateTopicPage(group, new CreateTopicInput { GroupId = groupId }))
            : NotFound();
    }

    [HttpPost]
    public async Task<IActionResult> Create([Bind(Prefix = "Input")] CreateTopicInput input, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (access.FindGroup(input.GroupId) is not { } group || !UserAccess.CanPost(group))
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var result = await posting.CreateTopicAsync(group.Id, access.UserId, input.Subject, input.Content, input.AttachmentIds, ct);
            if (result.Succeeded)
            {
                this.FlashSuccess("主題已建立。");
                return RedirectToAction(nameof(Details), new { id = result.Value });
            }

            ModelState.AddModelError(string.Empty, result.Error!);
        }

        return View(new CreateTopicPage(group, input) { StagedFiles = await GetStagedFilesAsync(input.AttachmentIds, access.UserId, ct) });
    }

    [HttpPost]
    public async Task<IActionResult> Reply([Bind(Prefix = "Reply")] ReplyInput input, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var (topic, group) = await FindTopicAsync(input.TopicId, access, ct);
        if (topic is null || group is null || !UserAccess.CanPost(group))
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var result = await posting.ReplyAsync(topic.Id, access.UserId, input.Content, input.AttachmentIds, ct);
            if (result.Succeeded)
            {
                this.FlashSuccess("回覆已送出。");
                return RedirectToAction(nameof(Details), null, new { id = topic.Id }, "post-" + result.Value);
            }

            ModelState.AddModelError(string.Empty, result.Error!);
        }

        var page = await BuildDetailsAsync(topic, group, access, null, input, ct);
        return View(nameof(Details), page with { StagedFiles = await GetStagedFilesAsync(input.AttachmentIds, access.UserId, ct) });
    }

    [HttpPost]
    public async Task<IActionResult> Pin(int id, bool pinned, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var (topic, group) = await FindTopicAsync(id, access, ct);
        if (topic is null || group is null || !access.CanModerate(group))
        {
            return NotFound();
        }

        await moderation.SetPinnedAsync(topic, pinned, ct);
        this.FlashSuccess(pinned ? "主題已置頂。" : "已取消置頂。");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var (topic, group) = await FindTopicAsync(id, access, ct);
        if (topic is null || group is null || !access.CanDeleteTopic)
        {
            return NotFound();
        }

        await moderation.DeleteTopicAsync(topic, ct);
        this.FlashSuccess($"已刪除主題「{topic.Subject}」。需要還原時，請在 {TrashRetention.Months} 個月內聯絡管理員。");
        return RedirectToAction(nameof(Index), new { groupId = group.Id });
    }

    [HttpPost]
    public async Task<IActionResult> DeletePost(int id, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var post = await db.Posts.Include(p => p.Topic).FirstOrDefaultAsync(p => p.Id == id && p.Topic != null, ct);
        if (post is null || access.FindGroup(post.Topic!.GroupId) is not { } group || !access.CanModerate(group))
        {
            return NotFound();
        }

        this.Flash(await moderation.DeletePostAsync(post, ct), $"已刪除帖子。需要還原時，請在 {TrashRetention.Months} 個月內聯絡管理員。");
        return RedirectToAction(nameof(Details), new { id = post.TopicId });
    }

    private async Task<TopicDetailsPage> BuildDetailsAsync(Topic topic, GroupAccess group, UserAccess access, int? page, ReplyInput reply, CancellationToken ct)
    {
        var posts = await queries.ListPostsAsync(topic.Id, page, ct);
        await queries.MarkReadAsync(topic.Id, access.UserId, topic.LastPostAt, ct);
        return new TopicDetailsPage(topic.Id, topic.Subject, topic.PinOrder is not null, group, posts, reply, UserAccess.CanPost(group), access.CanModerate(group), access.CanDeleteTopic);
    }

    /// <summary>SEC-AZ-03：主題不存在與沒有權限都回傳 null，呼叫端一律回應 404</summary>
    private async Task<(Topic? Topic, GroupAccess? Group)> FindTopicAsync(int id, UserAccess access, CancellationToken ct)
    {
        var topic = await db.Topics.FirstOrDefaultAsync(t => t.Id == id, ct);
        return (topic, topic is null ? null : access.FindGroup(topic.GroupId));
    }

    /// <summary>表單送出失敗時，把已經上傳的檔案帶回畫面，不必重傳</summary>
    private async Task<IReadOnlyList<AttachmentView>> GetStagedFilesAsync(IReadOnlyCollection<int> ids, int userId, CancellationToken ct) =>
        await db.Attachments.AsNoTracking()
            .Where(a => ids.Contains(a.Id) && a.PostId == null && a.UploadedById == userId)
            .OrderBy(a => a.Id)
            .Select(a => new AttachmentView(a.Id, a.OriginalFileName, a.FileSize))
            .ToListAsync(ct);
}

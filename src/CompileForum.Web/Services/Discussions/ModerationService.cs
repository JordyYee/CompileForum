using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Discussions;

public sealed record DeletedTopicRow(int Id, string Subject, string GroupName, string? DeletedBy, DateTime? DeletedAt);

public sealed record DeletedPostRow(int Id, string Subject, string GroupName, string? Author, DateTime CreatedAt, string Excerpt, int AttachmentCount, bool TopicIsDeleted, string? DeletedBy, DateTime? DeletedAt);

/// <summary>置頂、刪除與還原。刪除只做標記，實體檔案不會刪除。呼叫端必須先確認權限。</summary>
public sealed class ModerationService(AppDbContext db, AuditService audit, IAccessService accessService, TimeProvider clock)
{
    private const int PageSize = 50;
    private const int ExcerptLength = 80;

    public async Task SetPinnedAsync(Topic topic, bool pinned, CancellationToken ct)
    {
        // 最近置頂的排最前面
        topic.PinOrder = pinned
            ? (await db.Topics.Where(t => t.GroupId == topic.GroupId).MinAsync(t => t.PinOrder, ct) ?? 1) - 1
            : null;
        audit.Add(AuditActions.TopicPinned, nameof(Topic), topic.Id, pinned ? "置頂" : "取消置頂");
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteTopicAsync(Topic topic, CancellationToken ct)
    {
        await MarkDeletedAsync(topic, ct);
        topic.PinOrder = null;
        audit.Add(AuditActions.TopicDeleted, nameof(Topic), topic.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task<OperationResult> DeletePostAsync(Post post, CancellationToken ct)
    {
        var openingId = await db.Posts.Where(p => p.TopicId == post.TopicId)
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .Select(p => p.Id)
            .FirstAsync(ct);
        if (openingId == post.Id)
        {
            return OperationResult.Failure("主題的第一則帖子不能單獨刪除，請改為刪除整個主題。");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await MarkDeletedAsync(post, ct);
        audit.Add(AuditActions.PostDeleted, nameof(Post), post.Id);
        await db.SaveChangesAsync(ct);
        await RecalculateAsync(post.TopicId, ct);
        await transaction.CommitAsync(ct);
        return OperationResult.Success();
    }

    public async Task<OperationResult> RestoreTopicAsync(int topicId, CancellationToken ct)
    {
        var topic = await db.Topics.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == topicId && t.IsDeleted, ct);
        if (topic is null)
        {
            return OperationResult.Failure("找不到這個已刪除的主題，可能已經還原。");
        }

        ClearDeleted(topic);
        audit.Add(AuditActions.TopicRestored, nameof(Topic), topic.Id);
        await db.SaveChangesAsync(ct);
        return OperationResult.Success();
    }

    public async Task<OperationResult> RestorePostAsync(int postId, CancellationToken ct)
    {
        var post = await db.Posts.IgnoreQueryFilters().Include(p => p.Topic).FirstOrDefaultAsync(p => p.Id == postId && p.IsDeleted, ct);
        if (post is null)
        {
            return OperationResult.Failure("找不到這則已刪除的帖子，可能已經還原。");
        }

        if (post.Topic!.IsDeleted)
        {
            return OperationResult.Failure("這則帖子所屬的主題也已刪除，請先還原主題。");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        ClearDeleted(post);
        audit.Add(AuditActions.PostRestored, nameof(Post), post.Id);
        await db.SaveChangesAsync(ct);
        await RecalculateAsync(post.TopicId, ct);
        await transaction.CommitAsync(ct);
        return OperationResult.Success();
    }

    public async Task<PagedResult<DeletedTopicRow>> ListDeletedTopicsAsync(int page, CancellationToken ct)
    {
        var query = db.Topics.IgnoreQueryFilters().AsNoTracking().Where(t => t.IsDeleted);
        var total = await query.CountAsync(ct);
        page = Math.Clamp(page, 1, Math.Max(1, (total + PageSize - 1) / PageSize));
        var rows = await query.OrderByDescending(t => t.DeletedAt).ThenByDescending(t => t.Id)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(t => new DeletedTopicRow(
                t.Id, t.Subject, t.Group!.Name,
                db.Users.Where(u => u.Id == t.DeletedById).Select(u => u.DisplayName).FirstOrDefault(), t.DeletedAt))
            .ToListAsync(ct);
        return new PagedResult<DeletedTopicRow>(rows, page, PageSize, total);
    }

    public async Task<PagedResult<DeletedPostRow>> ListDeletedPostsAsync(int page, CancellationToken ct)
    {
        var query = db.Posts.IgnoreQueryFilters().AsNoTracking().Where(p => p.IsDeleted);
        var total = await query.CountAsync(ct);
        page = Math.Clamp(page, 1, Math.Max(1, (total + PageSize - 1) / PageSize));
        var rows = await query.OrderByDescending(p => p.DeletedAt).ThenByDescending(p => p.Id)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(p => new DeletedPostRow(
                p.Id, p.Topic!.Subject, p.Topic.Group!.Name, p.Author!.DisplayName, p.CreatedAt,
                p.Content.Substring(0, ExcerptLength), p.Attachments.Count, p.Topic.IsDeleted,
                db.Users.Where(u => u.Id == p.DeletedById).Select(u => u.DisplayName).FirstOrDefault(), p.DeletedAt))
            .ToListAsync(ct);
        return new PagedResult<DeletedPostRow>(rows, page, PageSize, total);
    }

    /// <summary>刪除或還原帖子後，重新計算回覆數與最後回覆人</summary>
    private async Task RecalculateAsync(int topicId, CancellationToken ct)
    {
        var posts = db.Posts.Where(p => p.TopicId == topicId);
        var count = await posts.CountAsync(ct);
        var last = await posts.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Select(p => new { p.AuthorId, p.CreatedAt })
            .FirstAsync(ct);
        var lastReplyById = count > 1 ? last.AuthorId : null;
        await db.Topics.Where(t => t.Id == topicId).ExecuteUpdateAsync(
            s => s.SetProperty(t => t.ReplyCount, count - 1)
                .SetProperty(t => t.LastReplyById, lastReplyById)
                .SetProperty(t => t.LastPostAt, last.CreatedAt),
            ct);
    }

    private async Task MarkDeletedAsync(ISoftDeletable item, CancellationToken ct)
    {
        item.IsDeleted = true;
        item.DeletedAt = clock.GetLocalNow().DateTime;
        item.DeletedById = (await accessService.GetAsync(ct))?.UserId;
    }

    private static void ClearDeleted(ISoftDeletable item)
    {
        item.IsDeleted = false;
        item.DeletedAt = null;
        item.DeletedById = null;
    }
}

using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Files;
using CompileForum.Web.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Discussions;

/// <summary>由管理員逐筆永久刪除「已刪除項目」裡的主題、帖子與附件檔案，無法還原。呼叫端必須先確認權限。</summary>
public sealed class TrashPurgeService(AppDbContext db, FileStorage storage, AuditService audit, ILogger<TrashPurgeService> logger)
{
    /// <summary>永久刪除主題，包含其中全部帖子與附件</summary>
    public Task<OperationResult> PurgeTopicAsync(int topicId, CancellationToken ct)
    {
        var topics = db.Topics.IgnoreQueryFilters().Where(t => t.Id == topicId && t.IsDeleted);
        var posts = db.Posts.IgnoreQueryFilters().Where(p => p.TopicId == topicId);
        return PurgeAsync(topics, posts, AuditActions.TopicPurged, nameof(Topic), topicId, ct);
    }

    /// <summary>永久刪除單一帖子與附件，主題和其他帖子不受影響</summary>
    public Task<OperationResult> PurgePostAsync(int postId, CancellationToken ct)
    {
        var posts = db.Posts.IgnoreQueryFilters().Where(p => p.Id == postId && p.IsDeleted);
        return PurgeAsync(null, posts, AuditActions.PostPurged, nameof(Post), postId, ct);
    }

    /// <summary>先移除索引、刪檔案，再刪資料。前面的步驟失敗時保留資料，可以再按一次，才不會留下沒有紀錄的檔案。</summary>
    private async Task<OperationResult> PurgeAsync(IQueryable<Topic>? topics, IQueryable<Post> posts, string action, string targetType, int targetId, CancellationToken ct)
    {
        await storage.TrashLock.WaitAsync(ct);
        try
        {
            if (topics is null ? !await posts.AnyAsync(ct) : !await topics.AnyAsync(ct))
            {
                return OperationResult.Failure("找不到這個已刪除的項目，可能已經還原或永久刪除。");
            }

            var postIds = await posts.Select(p => p.Id).ToListAsync(ct);
            var files = await db.Attachments.AsNoTracking().Where(a => a.PostId != null && postIds.Contains(a.PostId.Value)).ToListAsync(ct);
            if (!await storage.RemoveFromIndexAsync(files))
            {
                logger.LogWarning("{TargetType} {TargetId} 的檔案索引無法更新", targetType, targetId);
                return OperationResult.Failure("「檔案索引.csv」正在使用中，還沒有刪除。請關閉該檔案後再試一次。");
            }

            // 開始刪檔案後不再接受取消，避免使用者關閉頁面時只刪了一部分
            if (files.Count(f => !storage.DeletePermanently(f)) is > 0 and var failed)
            {
                logger.LogWarning("{TargetType} {TargetId} 有 {Count} 個檔案無法刪除", targetType, targetId, failed);
                return OperationResult.Failure($"有 {failed} 個附件檔案正在使用中，無法刪除。其他附件可能已經刪除，請不要還原，稍後再按一次「刪除」。");
            }

            await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
            await db.Attachments.Where(a => a.PostId != null && postIds.Contains(a.PostId.Value)).ExecuteDeleteAsync(CancellationToken.None);
            await posts.ExecuteDeleteAsync(CancellationToken.None);
            if (topics is not null)
            {
                await topics.ExecuteDeleteAsync(CancellationToken.None);
            }

            await audit.WriteAsync(action, targetType, targetId, $"帖子 {postIds.Count} 則，附件 {files.Count} 個");
            await transaction.CommitAsync(CancellationToken.None);
            return OperationResult.Success();
        }
        finally
        {
            storage.TrashLock.Release();
        }
    }
}

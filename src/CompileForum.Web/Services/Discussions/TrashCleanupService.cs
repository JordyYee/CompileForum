using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Services.Files;
using CompileForum.Web.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Discussions;

/// <summary>清除超過保留期限的主題、帖子與附件，並補搬刪除當下沒有搬成功的檔案</summary>
public sealed class TrashCleanupService(AppDbContext db, FileStorage storage, AuditService audit, TimeProvider clock, ILogger<TrashCleanupService> logger)
{
    /// <summary>刪除當下檔案可能正在下載而搬不動，這裡再搬一次</summary>
    public async Task MoveRemainingFilesAsync(CancellationToken ct)
    {
        await storage.TrashLock.WaitAsync(ct);
        try
        {
            var files = await db.Posts.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.IsDeleted || p.Topic!.IsDeleted)
                .SelectMany(p => p.Attachments)
                .ToListAsync(ct);
            files.ForEach(f => storage.MoveToTrash(f));
        }
        finally
        {
            storage.TrashLock.Release();
        }
    }

    /// <summary>永久刪除到期的項目，回傳刪除的主題數與帖子數</summary>
    public async Task<(int Topics, int Posts)> PurgeExpiredAsync(CancellationToken ct)
    {
        // 各月天數不同，先多取幾天，再用畫面上顯示的同一個到期時間判斷
        var now = clock.GetLocalNow().DateTime;
        var roughLimit = now.AddMonths(-TrashRetention.Months).AddDays(3);
        var topics = await db.Topics.IgnoreQueryFilters().Where(t => t.IsDeleted && t.DeletedAt <= roughLimit)
            .Select(t => new { t.Id, t.DeletedAt }).ToListAsync(ct);
        var purgedTopics = 0;
        foreach (var topic in topics.Where(t => IsExpired(t.DeletedAt, now)))
        {
            purgedTopics += await PurgeTopicAsync(topic.Id, topic.DeletedAt, ct) ? 1 : 0;
        }

        var posts = await db.Posts.IgnoreQueryFilters().Where(p => p.IsDeleted && p.DeletedAt <= roughLimit)
            .Select(p => new { p.Id, p.DeletedAt }).ToListAsync(ct);
        var purgedPosts = 0;
        foreach (var post in posts.Where(p => IsExpired(p.DeletedAt, now)))
        {
            purgedPosts += await PurgePostAsync(post.Id, post.DeletedAt, ct) ? 1 : 0;
        }

        return (purgedTopics, purgedPosts);
    }

    private static bool IsExpired(DateTime? deletedAt, DateTime now) => TrashRetention.For(deletedAt, now)?.ExpiresAt <= now;

    private Task<bool> PurgeTopicAsync(int topicId, DateTime? deletedAt, CancellationToken ct)
    {
        // 比對刪除時間：等待期間如果還原過，就不能再刪
        var topics = db.Topics.IgnoreQueryFilters().Where(t => t.Id == topicId && t.IsDeleted && t.DeletedAt == deletedAt);
        var posts = db.Posts.IgnoreQueryFilters().Where(p => p.TopicId == topicId);
        return PurgeAsync(topics, posts, AuditActions.TopicPurged, nameof(Topic), topicId, ct);
    }

    private Task<bool> PurgePostAsync(int postId, DateTime? deletedAt, CancellationToken ct)
    {
        var posts = db.Posts.IgnoreQueryFilters().Where(p => p.Id == postId && p.IsDeleted && p.DeletedAt == deletedAt);
        return PurgeAsync(null, posts, AuditActions.PostPurged, nameof(Post), postId, ct);
    }

    /// <summary>先移除索引、刪檔案，再刪資料。前面的步驟失敗時保留資料，下次再試，才不會留下沒有紀錄的檔案。</summary>
    private async Task<bool> PurgeAsync(IQueryable<Topic>? topics, IQueryable<Post> posts, string action, string targetType, int targetId, CancellationToken ct)
    {
        await storage.TrashLock.WaitAsync(ct);
        try
        {
            if (topics is null ? !await posts.AnyAsync(ct) : !await topics.AnyAsync(ct))
            {
                return false;
            }

            var postIds = await posts.Select(p => p.Id).ToListAsync(ct);
            var files = await db.Attachments.AsNoTracking().Where(a => a.PostId != null && postIds.Contains(a.PostId.Value)).ToListAsync(ct);
            if (!await storage.RemoveFromIndexAsync(files))
            {
                logger.LogWarning("{TargetType} {TargetId} 的檔案索引無法更新，下次再試", targetType, targetId);
                return false;
            }

            if (files.Count(f => !storage.DeletePermanently(f)) is > 0 and var failed)
            {
                logger.LogWarning("{TargetType} {TargetId} 有 {Count} 個檔案無法刪除，下次再試", targetType, targetId, failed);
                return false;
            }

            await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
            await db.Attachments.Where(a => a.PostId != null && postIds.Contains(a.PostId.Value)).ExecuteDeleteAsync(CancellationToken.None);
            await posts.ExecuteDeleteAsync(CancellationToken.None);
            if (topics is not null)
            {
                await topics.ExecuteDeleteAsync(CancellationToken.None);
            }

            await audit.WriteAsync(action, targetType, targetId, $"保留期滿，帖子 {postIds.Count} 則，附件 {files.Count} 個");
            await transaction.CommitAsync(CancellationToken.None);
            return true;
        }
        finally
        {
            storage.TrashLock.Release();
        }
    }
}

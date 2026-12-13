using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Files;
using CompileForum.Web.Services.Sutras;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Discussions;

/// <summary>發新主題與回覆。呼叫端必須先確認使用者可以在該組別發帖。</summary>
public sealed class PostingService(AppDbContext db, AttachmentService attachments, FileStorage storage, TimeProvider clock)
{
    public async Task<OperationResult<int>> CreateTopicAsync(int groupId, int userId, string subject, string? content, IReadOnlyCollection<int> attachmentIds, CancellationToken ct)
    {
        var staged = await attachments.GetStagedAsync(attachmentIds, userId, ct);
        if (!staged.Succeeded)
        {
            return OperationResult.Failure<int>(staged.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var post = await AddTopicAsync(groupId, userId, subject, content, staged.Value, ct);
        await transaction.CommitAsync(ct);
        await WriteIndexAsync([post]);
        return OperationResult.Success(post.TopicId);
    }

    public async Task<OperationResult<int>> ReplyAsync(int topicId, int userId, string? content, IReadOnlyCollection<int> attachmentIds, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(content) && attachmentIds.Count == 0)
        {
            return OperationResult.Failure<int>("請填寫內容，或至少附上一個檔案。");
        }

        var staged = await attachments.GetStagedAsync(attachmentIds, userId, ct);
        if (!staged.Succeeded)
        {
            return OperationResult.Failure<int>(staged.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var post = await AddReplyAsync(topicId, userId, content, staged.Value, ct);
        await transaction.CommitAsync(ct);
        await WriteIndexAsync([post]);
        return OperationResult.Success(post.Id);
    }

    /// <summary>加入新主題並立即寫入，發起人視為已讀。必須在交易中呼叫。</summary>
    internal async Task<Post> AddTopicAsync(int groupId, int userId, string subject, string? content, IEnumerable<Attachment> files, CancellationToken ct)
    {
        var now = clock.GetLocalNow().DateTime;
        subject = subject.Trim();
        var name = SutraNameParser.Parse(subject);
        var topic = new Topic
        {
            GroupId = groupId,
            Subject = subject,
            SutraNo = name?.SutraNo,
            VolumeNo = name?.VolumeNo,
            CreatedById = userId,
            CreatedAt = now,
            LastPostAt = now,
        };
        var post = BuildPost(userId, content, files, now);
        post.Topic = topic;
        db.Posts.Add(post);
        await db.SaveChangesAsync(ct);
        db.TopicReads.Add(new TopicRead { TopicId = topic.Id, UserId = userId, LastReadAt = now });
        await db.SaveChangesAsync(ct);
        return post;
    }

    /// <summary>加入回覆並立即寫入。必須在交易中呼叫；先新增帖子、最後才更新主題，避免同時回覆時互相鎖死。</summary>
    internal async Task<Post> AddReplyAsync(int topicId, int userId, string? content, IEnumerable<Attachment> files, CancellationToken ct)
    {
        var now = clock.GetLocalNow().DateTime;
        var post = BuildPost(userId, content, files, now);
        post.TopicId = topicId;
        db.Posts.Add(post);
        await db.SaveChangesAsync(ct);

        // 發文前已經讀到最新的人，自己的回覆不應該讓主題變成未讀
        await db.TopicReads
            .Where(r => r.TopicId == topicId && r.UserId == userId && db.Topics.Any(t => t.Id == topicId && t.LastPostAt <= r.LastReadAt))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.LastReadAt, now), ct);
        await db.Topics.Where(t => t.Id == topicId).ExecuteUpdateAsync(
            s => s.SetProperty(t => t.ReplyCount, t => t.ReplyCount + 1)
                .SetProperty(t => t.LastReplyById, userId)
                .SetProperty(t => t.LastPostAt, now),
            ct);
        return post;
    }

    /// <summary>把已送出的檔案寫進資料夾索引</summary>
    internal async Task WriteIndexAsync(IEnumerable<Post> posts)
    {
        var ids = posts.SelectMany(p => p.Attachments).Select(a => a.Id).ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var entries = await db.Attachments.AsNoTracking()
            .Where(a => ids.Contains(a.Id))
            .OrderBy(a => a.Id)
            .Select(a => new StoredFileIndexEntry(
                a.Id,
                a.RelativePath,
                a.OriginalFileName,
                a.Post!.Topic!.Group!.Name,
                a.Post.Topic.Subject,
                a.UploadedBy == null ? string.Empty : a.UploadedBy.DisplayName,
                a.UploadedAt))
            .ToListAsync();
        await storage.AppendIndexAsync(entries);
    }

    private static Post BuildPost(int userId, string? content, IEnumerable<Attachment> files, DateTime now)
    {
        var post = new Post { AuthorId = userId, Content = content?.Trim() ?? string.Empty, CreatedAt = now };
        foreach (var file in files)
        {
            post.Attachments.Add(file);
        }

        return post;
    }
}

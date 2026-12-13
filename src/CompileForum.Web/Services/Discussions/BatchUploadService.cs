using CompileForum.Web.Data;
using CompileForum.Web.Data.Configurations;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Files;
using CompileForum.Web.Services.Sutras;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Discussions;

/// <param name="TopicId">放到既有主題時填寫</param>
/// <param name="NewSubject">開新主題時填寫</param>
public sealed record BatchEntry(int AttachmentId, int? TopicId, string? NewSubject);

public sealed record BatchOutcome(int FileCount, int RepliedCount, int CreatedCount);

public sealed record TopicOption(int Id, string Subject);

/// <summary>批次上傳：建議每個檔案對應的主題，並在使用者確認後一次送出。呼叫端必須先確認組別權限。</summary>
public sealed class BatchUploadService(AppDbContext db, AttachmentService attachments, PostingService posting)
{
    private const int MaxSearchResults = 20;

    public async Task<IReadOnlyList<MatchSuggestion>> MatchAsync(int groupId, IEnumerable<string> fileNames, CancellationToken ct)
    {
        var topics = await db.Topics.AsNoTracking()
            .Where(t => t.GroupId == groupId)
            .Select(t => new MatchableTopic(t.Id, t.Subject, t.SutraNo, t.VolumeNo, t.LastPostAt))
            .ToListAsync(ct);
        var matcher = new TopicMatcher(topics);
        return fileNames.Select(matcher.Match).ToList();
    }

    public async Task<IReadOnlyList<TopicOption>> SearchTopicsAsync(int groupId, string? search, CancellationToken ct) =>
        await TopicQueries.ApplySearch(db.Topics.AsNoTracking().Where(t => t.GroupId == groupId), search)
            .OrderByDescending(t => t.LastPostAt)
            .Take(MaxSearchResults)
            .Select(t => new TopicOption(t.Id, t.Subject))
            .ToListAsync(ct);

    /// <summary>全部成功或全部不送出。同一個主題的檔案合併成一則帖子。</summary>
    public async Task<OperationResult<BatchOutcome>> SubmitAsync(int groupId, int userId, string? content, IReadOnlyList<BatchEntry> entries, CancellationToken ct)
    {
        if (Validate(entries) is { } error)
        {
            return OperationResult.Failure<BatchOutcome>(error);
        }

        var staged = await attachments.GetStagedAsync(entries.Select(e => e.AttachmentId).ToList(), userId, ct);
        if (!staged.Succeeded)
        {
            return OperationResult.Failure<BatchOutcome>(staged.Error!);
        }

        var files = staged.Value.ToDictionary(a => a.Id);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var targets = await ResolveTargetsAsync(groupId, entries, ct);
        if (!targets.Succeeded)
        {
            return OperationResult.Failure<BatchOutcome>(targets.Error!);
        }

        var posts = new List<Post>();
        var (replies, newTopics) = targets.Value;

        // 依編號順序處理，兩個人同時批次上傳到相同主題時才不會互相鎖死
        foreach (var (topicId, ids) in replies.OrderBy(r => r.Key))
        {
            posts.Add(await posting.AddReplyAsync(topicId, userId, content, ids.Select(id => files[id]), ct));
        }

        foreach (var (subject, ids) in newTopics)
        {
            posts.Add(await posting.AddTopicAsync(groupId, userId, subject, content, ids.Select(id => files[id]), ct));
        }

        await transaction.CommitAsync(ct);
        await posting.WriteIndexAsync(posts);
        return OperationResult.Success(new BatchOutcome(files.Count, replies.Count, newTopics.Count));
    }

    private static string? Validate(IReadOnlyList<BatchEntry> entries)
    {
        if (entries.Count == 0)
        {
            return "請先加入檔案。";
        }

        if (entries.Any(e => e.TopicId is null == string.IsNullOrWhiteSpace(e.NewSubject)))
        {
            return "還有檔案沒有選擇主題。";
        }

        if (entries.Any(e => e.NewSubject?.Trim().Length > FieldLengths.Subject))
        {
            return $"主題名稱不可超過 {FieldLengths.Subject} 個字。";
        }

        return entries.DistinctBy(e => e.AttachmentId).Count() == entries.Count ? null : "檔案重複，請重新整理頁面後再試。";
    }

    /// <summary>分成「回覆既有主題」與「開新主題」。名稱與既有主題完全相同的新主題，改為回覆該主題，避免重複。</summary>
    private async Task<OperationResult<(Dictionary<int, List<int>> Replies, Dictionary<string, List<int>> NewTopics)>> ResolveTargetsAsync(
        int groupId, IReadOnlyList<BatchEntry> entries, CancellationToken ct)
    {
        var topicIds = entries.Where(e => e.TopicId is not null).Select(e => e.TopicId!.Value).Distinct().ToList();
        var validCount = await db.Topics.CountAsync(t => t.GroupId == groupId && topicIds.Contains(t.Id), ct);
        if (validCount != topicIds.Count)
        {
            return OperationResult.Failure<(Dictionary<int, List<int>>, Dictionary<string, List<int>>)>("部分主題已被刪除或不屬於這個組別，請重新選擇。");
        }

        var subjects = entries.Where(e => e.NewSubject is not null).Select(e => e.NewSubject!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var existing = (await db.Topics.Where(t => t.GroupId == groupId && subjects.Contains(t.Subject))
                .OrderByDescending(t => t.LastPostAt)
                .Select(t => new TopicOption(t.Id, t.Subject))
                .ToListAsync(ct))
            .DistinctBy(t => t.Subject.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(t => t.Subject.Trim(), t => t.Id, StringComparer.OrdinalIgnoreCase);

        var replies = new Dictionary<int, List<int>>();
        var newTopics = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var subject = entry.NewSubject?.Trim();
            if (entry.TopicId is { } topicId || existing.TryGetValue(subject!, out topicId))
            {
                Append(replies, topicId, entry.AttachmentId);
            }
            else
            {
                Append(newTopics, subject!, entry.AttachmentId);
            }
        }

        return OperationResult.Success((replies, newTopics));
    }

    private static void Append<TKey>(Dictionary<TKey, List<int>> map, TKey key, int attachmentId)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list))
        {
            map[key] = list = [];
        }

        list.Add(attachmentId);
    }
}

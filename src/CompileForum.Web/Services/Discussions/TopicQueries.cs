using System.Linq.Expressions;
using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Discussions;

public sealed record TopicRow(int Id, string Subject, string? Author, int ReplyCount, string? LastReplier, DateTime LastPostAt, bool IsPinned, bool IsUnread);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => Math.Max(1, (TotalCount + PageSize - 1) / PageSize);
}

public sealed record AttachmentView(int Id, string FileName, long FileSize);

public sealed record PostView(int Id, int Number, string? Author, string Content, DateTime CreatedAt, IReadOnlyList<AttachmentView> Attachments)
{
    public bool IsOpening => Number == 1;
}

/// <summary>主題與帖子的查詢。呼叫端必須先確認使用者看得到該組別。</summary>
public sealed class TopicQueries(AppDbContext db, TimeProvider clock)
{
    public const string DefaultSort = "time";
    private const int TopicPageSize = 50;
    private const int PostPageSize = 50;
    private const int MaxSearchTerms = 5;

    /// <summary>SEC-IN-03：排序欄位白名單，第二個值是預設是否由大到小</summary>
    private static readonly Dictionary<string, (Expression<Func<Topic, object?>> Key, bool Descending)> Sorts = new()
    {
        ["time"] = (t => t.LastPostAt, true),
        ["subject"] = (t => t.Subject, false),
        ["author"] = (t => t.CreatedBy!.DisplayName, false),
        ["replies"] = (t => t.ReplyCount, true),
        ["replier"] = (t => t.LastReplyBy!.DisplayName, false),
    };

    public static string NormalizeSort(string? sort) => sort is not null && Sorts.ContainsKey(sort) ? sort : DefaultSort;

    public async Task<PagedResult<TopicRow>> ListAsync(int groupId, int userId, string? search, string sort, int page, CancellationToken ct)
    {
        var query = ApplySearch(db.Topics.AsNoTracking().Where(t => t.GroupId == groupId), search);
        var total = await query.CountAsync(ct);
        page = Math.Clamp(page, 1, Math.Max(1, (total + TopicPageSize - 1) / TopicPageSize));

        var (key, descending) = Sorts[NormalizeSort(sort)];
        var pinnedFirst = query.OrderBy(t => t.PinOrder == null).ThenBy(t => t.PinOrder);
        var ordered = (descending ? pinnedFirst.ThenByDescending(key) : pinnedFirst.ThenBy(key)).ThenByDescending(t => t.Id);
        var items = await ordered
            .Skip((page - 1) * TopicPageSize)
            .Take(TopicPageSize)
            .Select(t => new TopicRow(
                t.Id,
                t.Subject,
                t.CreatedBy!.DisplayName,
                t.ReplyCount,
                t.LastReplyBy!.DisplayName,
                t.LastPostAt,
                t.PinOrder != null,
                !db.TopicReads.Any(r => r.TopicId == t.Id && r.UserId == userId && r.LastReadAt >= t.LastPostAt)))
            .ToListAsync(ct);
        return new PagedResult<TopicRow>(items, page, TopicPageSize, total);
    }

    /// <param name="page">null 表示最後一頁，讓人先看到最新的回覆</param>
    public async Task<PagedResult<PostView>> ListPostsAsync(int topicId, int? page, CancellationToken ct)
    {
        var query = db.Posts.AsNoTracking().Where(p => p.TopicId == topicId);
        var total = await query.CountAsync(ct);
        var lastPage = Math.Max(1, (total + PostPageSize - 1) / PostPageSize);
        var current = Math.Clamp(page ?? lastPage, 1, lastPage);
        var offset = (current - 1) * PostPageSize;

        var rows = await query
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .Skip(offset)
            .Take(PostPageSize)
            .Select(p => new
            {
                p.Id,
                Author = p.Author == null ? null : p.Author.DisplayName + (p.Author.Honorific ?? string.Empty),
                p.Content,
                p.CreatedAt,
                Attachments = p.Attachments.OrderBy(a => a.Id).Select(a => new AttachmentView(a.Id, a.OriginalFileName, a.FileSize)).ToList(),
            })
            .AsSplitQuery()
            .ToListAsync(ct);
        var posts = rows.Select((p, i) => new PostView(p.Id, offset + i + 1, p.Author, p.Content, p.CreatedAt, p.Attachments)).ToList();
        return new PagedResult<PostView>(posts, current, PostPageSize, total);
    }

    public async Task MarkReadAsync(int topicId, int userId, DateTime lastPostAt, CancellationToken ct)
    {
        var now = clock.GetLocalNow().DateTime;
        var readAt = now > lastPostAt ? now : lastPostAt;
        var updated = await db.TopicReads
            .Where(r => r.TopicId == topicId && r.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.LastReadAt, readAt), ct);
        if (updated > 0)
        {
            return;
        }

        var entry = db.TopicReads.Add(new TopicRead { TopicId = topicId, UserId = userId, LastReadAt = readAt });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            entry.State = EntityState.Detached; // 同一人同時開了兩個分頁，另一個要求已經寫入
        }
    }

    internal static IQueryable<Topic> ApplySearch(IQueryable<Topic> query, string? search)
    {
        var terms = (search ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(MaxSearchTerms);
        foreach (var term in terms)
        {
            var pattern = $"%{EscapeLike(term)}%";
            query = query.Where(t => EF.Functions.Like(t.Subject, pattern, "\\"));
        }

        return query;
    }

    /// <summary>SEC-DB-06：% _ [ 視為一般文字</summary>
    internal static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");
}

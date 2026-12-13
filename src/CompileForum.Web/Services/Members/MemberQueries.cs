using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Discussions;
using CompileForum.Web.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Members;

/// <summary>清單上的 Email 一律遮罩（SEC-PII），完整內容在成員資料頁查看並留下紀錄</summary>
public sealed record MemberRow(int Id, string Name, string? MemberNo, string? ClassName, string? ClassTime, string? ClassRoom, string MaskedEmail, SystemRole Role, bool IsRegistered, bool IsSuspended, bool IsLeader, DateTime? LastLoginAt);

public sealed record UnregisteredRow(int Id, string Name, string MaskedEmail, string GroupNames, DateTime CreatedAt, DateTime? LastNoticeSentAt, bool CanDelete);

public sealed record EmailEntry(string Name, string Email);

/// <summary>成員資料的查詢。呼叫端必須先確認權限。</summary>
public sealed class MemberQueries(AppDbContext db)
{
    private const int PageSize = 50;

    public async Task<PagedResult<MemberRow>> ListAsync(GroupAccess group, bool suspended, string? search, int page, CancellationToken ct)
    {
        var query = suspended ? db.Users.AsNoTracking().Where(u => u.IsSuspended) : InGroup(group);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{TopicQueries.EscapeLike(search.Trim())}%";
            query = query.Where(u => EF.Functions.Like(u.DisplayName, pattern, "\\") || EF.Functions.Like(u.MemberNo!, pattern, "\\"));
        }

        var total = await query.CountAsync(ct);
        page = Math.Clamp(page, 1, Math.Max(1, (total + PageSize - 1) / PageSize));
        var users = await query.OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .ToListAsync(ct);
        var leaderIds = await GetLeaderIdsAsync(group.Id, ct);
        var rows = users.Select(u => new MemberRow(
            u.Id, u.NameWithHonorific, u.MemberNo, u.ClassName, u.ClassTime, u.ClassRoom, PersonalData.MaskEmail(u.Email),
            u.Role, u.IsRegistered, u.IsSuspended, !suspended && leaderIds.Contains(u.Id), u.LastLoginAt)).ToList();
        return new PagedResult<MemberRow>(rows, page, PageSize, total);
    }

    /// <summary>組別的全部成員，用在成員調整頁</summary>
    public async Task<IReadOnlyList<MemberRow>> ListAllAsync(GroupAccess group, CancellationToken ct)
    {
        var leaderIds = await GetLeaderIdsAsync(group.Id, ct);
        var users = await InGroup(group).OrderBy(u => u.DisplayName).ThenBy(u => u.Id).ToListAsync(ct);
        return users.Select(u => new MemberRow(
            u.Id, u.NameWithHonorific, u.MemberNo, u.ClassName, u.ClassTime, u.ClassRoom, PersonalData.MaskEmail(u.Email),
            u.Role, u.IsRegistered, u.IsSuspended, leaderIds.Contains(u.Id), u.LastLoginAt)).ToList();
    }

    /// <param name="groupIds">null 表示全部（系統管理員）</param>
    public async Task<IReadOnlyList<UnregisteredRow>> ListUnregisteredAsync(IReadOnlyCollection<int>? groupIds, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking().Where(u => !u.IsRegistered && !u.IsSuspended);
        if (groupIds is not null)
        {
            query = query.Where(u => u.Memberships.Any(m => groupIds.Contains(m.GroupId)));
        }

        var rows = await query.OrderByDescending(u => u.CreatedAt).ThenBy(u => u.Id)
            .Select(u => new
            {
                u.Id,
                Name = u.DisplayName + (u.Honorific ?? string.Empty),
                u.Email,
                Groups = u.Memberships.Select(m => m.Group!.Name).ToList(),
                u.CreatedAt,
                u.LastNoticeSentAt,
                HasPosts = db.Posts.IgnoreQueryFilters().Any(p => p.AuthorId == u.Id),
            })
            .ToListAsync(ct);
        return rows.Select(u => new UnregisteredRow(
            u.Id, u.Name, PersonalData.MaskEmail(u.Email), string.Join("、", u.Groups), u.CreatedAt, u.LastNoticeSentAt, !u.HasPosts)).ToList();
    }

    public async Task<IReadOnlyList<EmailEntry>> ListEmailsAsync(GroupAccess group, CancellationToken ct)
    {
        var users = await InGroup(group).Where(u => !u.IsSuspended)
            .OrderBy(u => u.DisplayName)
            .Select(u => new { u.DisplayName, u.Email, u.Email2 })
            .ToListAsync(ct);
        return users
            .SelectMany(u => new[] { u.Email, u.Email2 }
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => new EmailEntry(u.DisplayName, e!.Trim())))
            .DistinctBy(e => (e.Name, e.Email.ToUpperInvariant()))
            .ToList();
    }

    /// <summary>操作者可以查看的成員：系統管理員看全部，組長只能看自己組內的人（SEC-AZ-03）</summary>
    public Task<AppUser?> FindVisibleAsync(UserAccess access, int userId, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking().Include(u => u.Memberships).ThenInclude(m => m.Group).Where(u => u.Id == userId);
        if (!access.IsAdmin)
        {
            var leadsRoot = access.MemberGroups.Any(g => g.IsRoot);
            var groupIds = access.MemberGroups.Select(g => g.Id).ToList();
            query = query.Where(u => !u.IsSuspended && (leadsRoot || u.Memberships.Any(m => groupIds.Contains(m.GroupId))));
        }

        return query.FirstOrDefaultAsync(ct);
    }

    /// <summary>編譯組包含所有使用中的成員，不看 GroupMembers</summary>
    private IQueryable<AppUser> InGroup(GroupAccess group) => group.IsRoot
        ? db.Users.AsNoTracking().Where(u => !u.IsSuspended)
        : db.Users.AsNoTracking().Where(u => !u.IsSuspended && u.Memberships.Any(m => m.GroupId == group.Id));

    private async Task<HashSet<int>> GetLeaderIdsAsync(int groupId, CancellationToken ct)
    {
        var leaders = await db.Groups.AsNoTracking().Where(g => g.Id == groupId).Select(g => new { g.LeaderId, g.DeputyLeaderId }).FirstOrDefaultAsync(ct);
        return new[] { leaders?.LeaderId, leaders?.DeputyLeaderId }.OfType<int>().ToHashSet();
    }
}

using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Security;

public sealed record GroupAccess(
    int Id,
    string Name,
    bool IsRoot,
    bool IsArchived,
    bool IsLeader,
    bool LeaderCanManageMembers,
    bool LeaderCanModerate);

/// <summary>
/// 目前登入者的權限。規則對應規劃文件第 6 節，所有權限判斷都集中在這裡（SEC-AZ-04）。
/// </summary>
public sealed class UserAccess(int userId, string name, SystemRole role, IReadOnlyList<GroupAccess> groups)
{
    public int UserId { get; } = userId;

    public string Name { get; } = name;

    public SystemRole Role { get; } = role;

    /// <summary>看得到的組別，最上層的編譯組排第一</summary>
    public IReadOnlyList<GroupAccess> Groups { get; } = groups;

    public bool IsAdmin => Role == SystemRole.Admin;

    private bool IsOverviewOrAdmin => Role is SystemRole.Overview or SystemRole.Admin;

    /// <summary>可以查看成員與信箱的組別</summary>
    public IEnumerable<GroupAccess> MemberGroups => Groups.Where(CanViewMembers);

    /// <summary>可以增減成員的組別</summary>
    public IEnumerable<GroupAccess> ManageableGroups => Groups.Where(CanManageMembers);

    public GroupAccess? FindGroup(int groupId) => Groups.FirstOrDefault(g => g.Id == groupId);

    public static bool CanPost(GroupAccess group) => !group.IsArchived;

    /// <summary>置頂主題、刪除帖子</summary>
    public bool CanModerate(GroupAccess group) => IsOverviewOrAdmin || (group.IsLeader && group.LeaderCanModerate);

    /// <summary>刪除整個主題。組長只能刪除帖子。</summary>
    public bool CanDeleteTopic => IsOverviewOrAdmin;

    /// <summary>查看已刪除項目，並還原或永久刪除。組長可以刪除帖子，但不能還原或永久刪除。</summary>
    public bool CanRestore => IsOverviewOrAdmin;

    public bool CanViewMembers(GroupAccess group) => IsAdmin || group.IsLeader;

    /// <summary>編譯組包含所有成員，不能個別增減</summary>
    public bool CanManageMembers(GroupAccess group) =>
        !group.IsRoot && !group.IsArchived && (IsAdmin || (group.IsLeader && group.LeaderCanManageMembers));
}

public interface IAccessService
{
    /// <summary>取得目前登入者的權限；帳號不存在或已停權時回傳 null</summary>
    Task<UserAccess?> GetAsync(CancellationToken ct = default);
}

/// <summary>每次要求都從資料庫讀取一次，停權與權限變更會立即生效</summary>
public sealed class AccessService(AppDbContext db, IHttpContextAccessor http) : IAccessService
{
    private UserAccess? _cached;
    private bool _loaded;

    public async Task<UserAccess?> GetAsync(CancellationToken ct = default)
    {
        if (!_loaded)
        {
            _cached = http.HttpContext?.User is { Identity.IsAuthenticated: true } principal
                ? await LoadAsync(principal.GetUserId(), ct)
                : null;
            _loaded = true;
        }

        return _cached;
    }

    private async Task<UserAccess?> LoadAsync(int userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId && !u.IsSuspended)
            .Select(u => new { u.DisplayName, u.Role })
            .FirstOrDefaultAsync(ct);
        if (user is null)
        {
            return null;
        }

        var seesAll = user.Role != SystemRole.Member;
        var rows = await db.Groups.AsNoTracking()
            .Where(g => seesAll || (!g.IsArchived &&
                (g.ParentGroupId == null || g.LeaderId == userId || g.DeputyLeaderId == userId || g.Members.Any(m => m.UserId == userId))))
            .Select(g => new GroupAccess(
                g.Id,
                g.Name,
                g.ParentGroupId == null && !g.IsArchived,
                g.IsArchived,
                g.LeaderId == userId || g.DeputyLeaderId == userId,
                g.LeaderCanManageMembers,
                g.LeaderCanModerate))
            .ToListAsync(ct);
        var ordered = rows
            .OrderByDescending(g => g.IsRoot)
            .ThenBy(g => g.IsArchived)
            .ThenBy(g => g.Name, GroupNameComparer.Instance)
            .ToList();
        return new UserAccess(userId, user.DisplayName, user.Role, ordered);
    }
}

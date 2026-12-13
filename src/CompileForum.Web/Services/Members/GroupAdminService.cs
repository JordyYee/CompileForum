using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Members;

public sealed record GroupRow(int Id, string Name, bool IsRoot, bool IsArchived, string? Leader, string? DeputyLeader, int MemberCount, int TopicCount, bool LeaderCanManageMembers, bool LeaderCanModerate);

public sealed record GroupSettings(string Name, int? LeaderId, int? DeputyLeaderId, bool LeaderCanManageMembers, bool LeaderCanModerate, bool IsArchived);

/// <summary>組別管理。組別不提供刪除，改為封存，避免舊系統「刪除組別後主題找不到」的問題。</summary>
public sealed class GroupAdminService(AppDbContext db, AuditService audit)
{
    public async Task<IReadOnlyList<GroupRow>> ListAsync(CancellationToken ct)
    {
        var rows = await db.Groups.AsNoTracking()
            .Select(g => new GroupRow(
                g.Id, g.Name, g.ParentGroupId == null && !g.IsArchived, g.IsArchived, g.Leader!.DisplayName, g.DeputyLeader!.DisplayName,
                g.ParentGroupId == null && !g.IsArchived ? db.Users.Count(u => !u.IsSuspended) : g.Members.Count,
                db.Topics.Count(t => t.GroupId == g.Id), g.LeaderCanManageMembers, g.LeaderCanModerate))
            .ToListAsync(ct);
        return rows.OrderByDescending(g => g.IsRoot).ThenBy(g => g.IsArchived).ThenBy(g => g.Name, GroupNameComparer.Instance).ToList();
    }

    public async Task<OperationResult<int>> CreateAsync(GroupSettings settings, CancellationToken ct)
    {
        if (await ValidateAsync(null, settings, ct) is { } error)
        {
            return OperationResult.Failure<int>(error);
        }

        var rootId = await db.Groups.Where(g => g.ParentGroupId == null && !g.IsArchived).Select(g => (int?)g.Id).FirstOrDefaultAsync(ct);
        var group = new Group { Name = settings.Name.Trim(), ParentGroupId = rootId };
        Apply(group, settings);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.Groups.Add(group);
        await db.SaveChangesAsync(ct);
        await AddLeadersAsMembersAsync(group, ct);
        audit.Add(AuditActions.GroupCreated, nameof(Group), group.Id, Describe(settings));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return OperationResult.Success(group.Id);
    }

    public async Task<OperationResult> UpdateAsync(Group group, GroupSettings settings, CancellationToken ct)
    {
        if (group.ParentGroupId is null && group.IsArchived != settings.IsArchived)
        {
            return OperationResult.Failure("這是系統保留的組別，不能變更封存狀態。");
        }

        if (await ValidateAsync(group.Id, settings, ct) is { } error)
        {
            return OperationResult.Failure(error);
        }

        Apply(group, settings);
        await AddLeadersAsMembersAsync(group, ct);
        audit.Add(AuditActions.GroupUpdated, nameof(Group), group.Id, Describe(settings));
        await db.SaveChangesAsync(ct);
        return OperationResult.Success();
    }

    private async Task<string?> ValidateAsync(int? groupId, GroupSettings settings, CancellationToken ct)
    {
        var name = settings.Name.Trim();
        if (await db.Groups.AnyAsync(g => g.Name == name && g.Id != groupId, ct))
        {
            return "已經有相同名稱的組別。";
        }

        if (settings.LeaderId is not null && settings.LeaderId == settings.DeputyLeaderId)
        {
            return "組長與副組長不能是同一人。";
        }

        var leaderIds = new[] { settings.LeaderId, settings.DeputyLeaderId }.OfType<int>().ToList();
        return await db.Users.CountAsync(u => leaderIds.Contains(u.Id) && !u.IsSuspended, ct) == leaderIds.Count
            ? null
            : "選擇的組長不存在或已停權。";
    }

    private static void Apply(Group group, GroupSettings settings)
    {
        group.Name = settings.Name.Trim();
        group.LeaderId = settings.LeaderId;
        group.DeputyLeaderId = settings.DeputyLeaderId;
        group.LeaderCanManageMembers = settings.LeaderCanManageMembers;
        group.LeaderCanModerate = settings.LeaderCanModerate;
        group.IsArchived = settings.IsArchived;
    }

    /// <summary>組長自動成為組員，與舊系統相同。編譯組包含所有人，不需要另外加入。</summary>
    private async Task AddLeadersAsMembersAsync(Group group, CancellationToken ct)
    {
        if (group.ParentGroupId is null)
        {
            return;
        }

        var leaderIds = new[] { group.LeaderId, group.DeputyLeaderId }.OfType<int>().ToList();
        var existing = await db.GroupMembers.Where(m => m.GroupId == group.Id && leaderIds.Contains(m.UserId)).Select(m => m.UserId).ToListAsync(ct);
        db.GroupMembers.AddRange(leaderIds.Except(existing).Select(id => new GroupMember { GroupId = group.Id, UserId = id }));
    }

    private static string Describe(GroupSettings s) =>
        $"組長 {s.LeaderId}，副組長 {s.DeputyLeaderId}，可增減成員 {s.LeaderCanManageMembers}，可刪帖 {s.LeaderCanModerate}，封存 {s.IsArchived}";
}

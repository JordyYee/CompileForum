using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Members;

/// <summary>成員可以修改的欄位</summary>
public sealed record MemberProfile(string? Honorific, string? MemberNo, string Email, string? Email2, string? ClassName, string? Teacher, string? ClassTime, string? ClassRoom);

/// <summary>成員資料修改、停權復權與系統角色。停權、復權與角色只有系統管理員可以操作。</summary>
public sealed class MemberAdminService(AppDbContext db, UserManager<AppUser> users, AuditService audit, TimeProvider clock)
{
    /// <param name="newName">null 表示不改姓名（本人不能自行改名）</param>
    public async Task<OperationResult> UpdateProfileAsync(AppUser user, MemberProfile profile, string? newName)
    {
        var emailChanged = !string.Equals(user.Email, profile.Email.Trim(), StringComparison.OrdinalIgnoreCase);
        user.DisplayName = newName?.Trim() ?? user.DisplayName;
        user.Honorific = profile.Honorific;
        user.MemberNo = profile.MemberNo?.Trim();
        user.Email = profile.Email.Trim();
        user.NormalizedEmail = users.NormalizeEmail(user.Email);
        user.Email2 = string.IsNullOrWhiteSpace(profile.Email2) ? null : profile.Email2.Trim();
        user.ClassName = profile.ClassName;
        user.Teacher = profile.Teacher?.Trim();
        user.ClassTime = profile.ClassTime;
        user.ClassRoom = profile.ClassRoom;
        if (emailChanged)
        {
            // 寄到舊信箱、還沒使用的重設密碼連結立即失效；同時登出其他裝置
            user.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        audit.Add(
            newName is null ? AuditActions.ProfileUpdated : AuditActions.MemberUpdated,
            nameof(AppUser), user.Id, emailChanged ? "包含變更 Email" : null);
        await db.SaveChangesAsync();
        return OperationResult.Success();
    }

    /// <summary>停權會移出所有組別並立即登出；擔任組長時必須先換人</summary>
    public async Task<OperationResult> SuspendAsync(int userId, int operatorId, CancellationToken ct)
    {
        if (userId == operatorId)
        {
            return OperationResult.Failure("不能停權自己的帳號。");
        }

        var user = await db.Users.Include(u => u.Memberships).FirstOrDefaultAsync(u => u.Id == userId && !u.IsSuspended, ct);
        if (user is null)
        {
            return OperationResult.Failure("找不到這位成員，或已經停權。");
        }

        var leading = await db.Groups.Where(g => !g.IsArchived && (g.LeaderId == userId || g.DeputyLeaderId == userId)).Select(g => g.Name).ToListAsync(ct);
        if (leading.Count > 0)
        {
            return OperationResult.Failure($"這位成員是「{string.Join("」「", leading.Take(3))}」的組長，請先在「組長職務」解除，或到組別管理更換組長。");
        }

        user.IsSuspended = true;
        user.SuspendedAt = clock.GetLocalNow().DateTime;
        user.Role = SystemRole.Member;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        db.GroupMembers.RemoveRange(user.Memberships);
        audit.Add(AuditActions.MemberSuspended, nameof(AppUser), userId, "原組別 " + string.Join(',', user.Memberships.Select(m => m.GroupId)));
        await db.SaveChangesAsync(ct);
        return OperationResult.Success();
    }

    /// <summary>復權後不屬於任何小組，需要重新加入</summary>
    public async Task<OperationResult> ResumeAsync(int userId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.IsSuspended, ct);
        if (user is null)
        {
            return OperationResult.Failure("找不到這位成員，或已經復權。");
        }

        user.IsSuspended = false;
        user.SuspendedAt = null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        audit.Add(AuditActions.MemberResumed, nameof(AppUser), userId);
        await db.SaveChangesAsync(ct);
        return OperationResult.Success();
    }

    /// <summary>SEC-AZ-06：管理員不能變更自己的角色，因此系統至少會保留一位管理員</summary>
    public async Task<OperationResult> ChangeRoleAsync(int userId, SystemRole role, int operatorId, CancellationToken ct)
    {
        if (userId == operatorId)
        {
            return OperationResult.Failure("不能變更自己的角色，請由另一位系統管理員操作。");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsSuspended, ct);
        if (user is null)
        {
            return OperationResult.Failure("找不到這位成員，或已經停權。");
        }

        if (user.Role != role)
        {
            audit.Add(AuditActions.MemberRoleChanged, nameof(AppUser), userId, $"{user.Role} → {role}");
            user.Role = role;
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync(ct);
        }

        return OperationResult.Success();
    }
}

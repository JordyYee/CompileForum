using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Mail;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Members;

/// <param name="SameName">以姓名找到；false 表示以登入帳號或會員編號找到</param>
public sealed record MemberMatch(int Id, string Name, bool SameName, string? MemberNo, string MaskedEmail, string? ClassName, bool IsSuspended, bool AlreadyInGroup);

public sealed record NewMember(string Name, string? Honorific, string Email);

/// <summary>組別成員的加入、移除與邀請。呼叫端必須先確認操作者可以增減這個組別的成員。</summary>
public sealed class MembershipService(AppDbContext db, UserManager<AppUser> users, MemberMailer mailer, AuditService audit, TimeProvider clock)
{
    /// <summary>
    /// 加入新成員前，先找出姓名、登入帳號或會員編號相符的人，避免同一人有兩個帳號。
    /// 只接受完全相符，不能用部分文字瀏覽其他組別的成員。
    /// </summary>
    public async Task<IReadOnlyList<MemberMatch>> FindMatchesAsync(string keyword, int groupId, CancellationToken ct)
    {
        var found = await Matching(keyword).AsNoTracking()
            .OrderBy(u => u.IsSuspended).ThenBy(u => u.Id)
            .Select(u => new { User = u, InGroup = u.Memberships.Any(m => m.GroupId == groupId) })
            .ToListAsync(ct);
        return found.Select(x => new MemberMatch(
            x.User.Id, x.User.NameWithHonorific, string.Equals(x.User.DisplayName, keyword.Trim(), StringComparison.OrdinalIgnoreCase), x.User.MemberNo, PersonalData.MaskEmail(x.User.Email),
            x.User.ClassName, x.User.IsSuspended, x.InGroup)).ToList();
    }

    /// <param name="keyword">必須與該成員的姓名、登入帳號或會員編號相符，避免只靠系統編號就能加入任意成員</param>
    /// <returns>成功時為成員的姓名</returns>
    public async Task<OperationResult<string>> AddExistingAsync(GroupAccess group, int userId, string keyword, string operatorName, CancellationToken ct)
    {
        var user = await Matching(keyword).FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return OperationResult.Failure<string>("找不到這位成員。");
        }

        if (user.IsSuspended)
        {
            return OperationResult.Failure<string>("這位成員已停權，請先由系統管理員復權。");
        }

        if (await db.GroupMembers.AnyAsync(m => m.GroupId == group.Id && m.UserId == userId, ct))
        {
            return OperationResult.Failure<string>("這位成員已經在組別中。");
        }

        db.GroupMembers.Add(new GroupMember { GroupId = group.Id, UserId = userId });
        audit.Add(AuditActions.GroupMemberAdded, nameof(Group), group.Id, $"成員 {userId}");
        await db.SaveChangesAsync(ct);
        mailer.SendAddedToGroup(user, operatorName, group.Name);
        return OperationResult.Success(user.DisplayName);
    }

    private IQueryable<AppUser> Matching(string keyword)
    {
        keyword = keyword.Trim();
        var userName = users.NormalizeName(keyword);
        return db.Users.Where(u => u.DisplayName == keyword || u.NormalizedUserName == userName || u.MemberNo == keyword);
    }

    /// <summary>建立新成員並寄出邀請信，同時通知編譯組的組長</summary>
    public async Task<OperationResult> CreateAsync(GroupAccess group, NewMember input, string operatorName, CancellationToken ct)
    {
        var user = new AppUser
        {
            DisplayName = input.Name.Trim(),
            Honorific = input.Honorific,
            Email = input.Email.Trim(),
            NormalizedEmail = users.NormalizeEmail(input.Email.Trim()),
            SecurityStamp = Guid.NewGuid().ToString("N"),
            CreatedAt = clock.GetLocalNow().DateTime,
            LockoutEnabled = true,
        };
        user.Memberships.Add(new GroupMember { GroupId = group.Id });

        // 帳號由本人報到時設定，此時還沒有帳號，因此不透過 UserManager.CreateAsync（它要求帳號必填）
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        audit.Add(AuditActions.MemberCreated, nameof(AppUser), user.Id, $"組別 {group.Id}");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await mailer.SendInvitationAsync(user);
        foreach (var leader in await GetRootLeadersAsync(ct))
        {
            mailer.SendNewMemberToLeader(leader, operatorName, user.DisplayName, group.Name);
        }

        return OperationResult.Success();
    }

    public async Task<OperationResult> RemoveAsync(GroupAccess group, int userId, CancellationToken ct)
    {
        if (await db.Groups.AnyAsync(g => g.Id == group.Id && (g.LeaderId == userId || g.DeputyLeaderId == userId), ct))
        {
            return OperationResult.Failure("組長不能移出自己的組別，請先由系統管理員更換組長。");
        }

        var membership = await db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == group.Id && m.UserId == userId, ct);
        if (membership is null)
        {
            return OperationResult.Failure("這位成員不在組別中。");
        }

        db.GroupMembers.Remove(membership);
        audit.Add(AuditActions.GroupMemberRemoved, nameof(Group), group.Id, $"成員 {userId}");
        await db.SaveChangesAsync(ct);
        return OperationResult.Success();
    }

    public async Task ResendInvitationAsync(AppUser user)
    {
        await mailer.SendInvitationAsync(user);
        await audit.WriteAsync(AuditActions.MemberNoticeSent, nameof(AppUser), user.Id, "重寄邀請信");
    }

    public async Task CorrectEmailAsync(AppUser user, string email, CancellationToken ct)
    {
        user.Email = email.Trim();
        user.NormalizedEmail = users.NormalizeEmail(user.Email);
        user.SecurityStamp = Guid.NewGuid().ToString("N"); // 寄到錯誤信箱的舊連結立即失效
        audit.Add(AuditActions.MemberUpdated, nameof(AppUser), user.Id, "更正未報到成員的 Email");
        await db.SaveChangesAsync(ct);
    }

    public async Task<OperationResult> DeleteUnregisteredAsync(AppUser user, CancellationToken ct)
    {
        if (await db.Posts.IgnoreQueryFilters().AnyAsync(p => p.AuthorId == user.Id, ct)
            || await db.Groups.AnyAsync(g => g.LeaderId == user.Id || g.DeputyLeaderId == user.Id, ct))
        {
            return OperationResult.Failure("這位成員已有帖子或擔任組長，不能刪除。");
        }

        db.Users.Remove(user);
        audit.Add(AuditActions.MemberRemoved, nameof(AppUser), user.Id, "刪除未報到成員");
        await db.SaveChangesAsync(ct);
        return OperationResult.Success();
    }

    /// <summary>系統上線後，分批通知還沒有密碼的既有成員。回傳這次寄出的人數。</summary>
    public async Task<int> SendNewPasswordNoticesAsync(int batchSize, CancellationToken ct)
    {
        var pending = await PendingPasswordUsers().OrderBy(u => u.Id).Take(batchSize).ToListAsync(ct);
        foreach (var user in pending)
        {
            await mailer.SendNewPasswordNoticeAsync(user);
            audit.Add(AuditActions.MemberNoticeSent, nameof(AppUser), user.Id, "通知設定新密碼");
        }

        await db.SaveChangesAsync(ct);
        return pending.Count;
    }

    public Task<int> CountPendingPasswordAsync(CancellationToken ct) => PendingPasswordUsers().CountAsync(ct);

    /// <summary>已報到、還沒設定新密碼、也還沒寄過通知的成員</summary>
    private IQueryable<AppUser> PendingPasswordUsers() =>
        db.Users.Where(u => u.IsRegistered && !u.IsSuspended && u.PasswordHash == null && u.LastNoticeSentAt == null && u.Email != null);

    private async Task<List<AppUser>> GetRootLeadersAsync(CancellationToken ct)
    {
        var root = await db.Groups.AsNoTracking().Include(g => g.Leader).Include(g => g.DeputyLeader)
            .FirstOrDefaultAsync(g => g.ParentGroupId == null && !g.IsArchived, ct);
        return new[] { root?.Leader, root?.DeputyLeader }.OfType<AppUser>().Where(u => !u.IsSuspended).DistinctBy(u => u.Id).ToList();
    }
}

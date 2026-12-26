using CompileForum.Web.Data;
using CompileForum.Web.Data.Configurations;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;

namespace CompileForum.Web.Services.Security;

public static class AuditActions
{
    public const string LoginSucceeded = "login.succeeded";
    public const string LoginFailed = "login.failed";
    public const string LoginLockedOut = "login.locked_out";
    public const string Logout = "logout";
    public const string AccessDenied = "access.denied";
    public const string PasswordResetRequested = "password.reset_requested";
    public const string PasswordChanged = "password.changed";
    public const string ProfileUpdated = "profile.updated";
    public const string TopicPinned = "topic.pinned";
    public const string TopicDeleted = "topic.deleted";
    public const string TopicRestored = "topic.restored";
    public const string TopicPurged = "topic.purged";
    public const string PostDeleted = "post.deleted";
    public const string PostRestored = "post.restored";
    public const string PostPurged = "post.purged";
    public const string MemberCreated = "member.created";
    public const string MemberUpdated = "member.updated";
    public const string MemberViewed = "member.viewed";
    public const string MemberListViewed = "member.list_viewed";
    public const string MemberSearched = "member.searched";
    public const string MemberRemoved = "member.deleted";
    public const string MemberSuspended = "member.suspended";
    public const string MemberResumed = "member.resumed";
    public const string MemberRoleChanged = "member.role_changed";
    public const string MemberNoticeSent = "member.notice_sent";
    public const string GroupMemberAdded = "group.member_added";
    public const string GroupMemberRemoved = "group.member_removed";
    public const string GroupCreated = "group.created";
    public const string GroupUpdated = "group.updated";
    public const string EmailListExported = "email_list.exported";
    public const string FileDownloaded = "file.downloaded";
    public const string FileZipDownloaded = "file.zip_downloaded";
    public const string FileMissing = "file.missing";
}

/// <summary>寫入稽核紀錄（SEC-LOG-05）。Detail 只放編號與設定值，不放密碼、權杖、Email、搜尋的文字。</summary>
public sealed class AuditService(AppDbContext db, IHttpContextAccessor http, TimeProvider clock)
{
    /// <summary>加入目前的 DbContext，由呼叫端與業務資料一起儲存</summary>
    public void Add(string action, string? targetType = null, int? targetId = null, string? detail = null, bool succeeded = true, int? actorId = null)
    {
        var context = http.HttpContext;
        if (actorId is null && context?.User.Identity?.IsAuthenticated == true)
        {
            actorId = context.User.GetUserId();
        }

        db.AuditLogs.Add(new AuditLog
        {
            OccurredAt = clock.GetLocalNow().DateTime,
            ActorId = actorId,
            IpAddress = context?.Connection.RemoteIpAddress?.ToString(),
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Succeeded = succeeded,
            Detail = detail is { Length: > FieldLengths.AuditDetail } ? detail[..FieldLengths.AuditDetail] : detail,
        });
    }

    public async Task WriteAsync(string action, string? targetType = null, int? targetId = null, string? detail = null, bool succeeded = true, int? actorId = null)
    {
        Add(action, targetType, targetId, detail, succeeded, actorId);
        await db.SaveChangesAsync();
    }
}

using Microsoft.AspNetCore.Identity;

namespace CompileForum.Web.Data.Entities;

/// <summary>系統層級角色。對應舊系統 Supervisor.authority。</summary>
public enum SystemRole
{
    /// <summary>一般成員（舊系統沒有 Supervisor 資料）</summary>
    Member = 0,

    /// <summary>總覽管理員（舊 authority 1）：看所有組別、置頂、刪除與還原主題、帖子</summary>
    Overview = 1,

    /// <summary>系統管理員（舊 authority 2、3）：全部功能</summary>
    Admin = 2,
}

/// <summary>成員。UserName 為登入帳號，尚未完成報到的成員沒有帳號。</summary>
public sealed class AppUser : IdentityUser<int>
{
    public required string DisplayName { get; set; }

    /// <summary>稱謂：法師、親教師、助教、師兄、師姐</summary>
    public string? Honorific { get; set; }

    public string? MemberNo { get; set; }

    public string? Email2 { get; set; }

    public string? ClassName { get; set; }

    public string? Teacher { get; set; }

    public string? ClassTime { get; set; }

    public string? ClassRoom { get; set; }

    public SystemRole Role { get; set; }

    /// <summary>是否已完成報到（舊 Person.adjusted &gt; 0）</summary>
    public bool IsRegistered { get; set; }

    public bool IsSuspended { get; set; }

    public DateTime? SuspendedAt { get; set; }

    /// <summary>最近一次成功寄出邀請信或重設密碼通知的時間</summary>
    public DateTime? LastNoticeSentAt { get; set; }

    public DateTime? LastLoginAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public ICollection<GroupMember> Memberships { get; } = [];

    public string NameWithHonorific => DisplayName + Honorific;
}

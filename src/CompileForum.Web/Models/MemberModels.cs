using System.ComponentModel.DataAnnotations;
using CompileForum.Web.Data.Configurations;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Services.Discussions;
using CompileForum.Web.Services.Members;
using CompileForum.Web.Services.Security;

namespace CompileForum.Web.Models;

/// <summary>成員資料的選項，沿用舊系統。稱謂、班別用下拉式選單，上課時間、地點仍可自行輸入其他內容。</summary>
public static class MemberOptions
{
    public static readonly string[] Honorifics = ["師兄", "師姐", "法師", "親教師", "助教"];

    public static readonly string[] ClassNames = ["進階班", "增上班", "禪淨班"];

    public static readonly string[] ClassTimes =
        ["週一晚上", "週二晚上", "週三晚上", "週四晚上", "週五晚上", "週六早上", "週六下午", "週六晚上", "單週六晚上", "雙週六晚上", "週日下午", "週日晚上"];

    public static readonly string[] ClassRooms =
        ["第一講堂(九樓)", "第二講堂(十樓)", "第三講堂(五樓)", "台中講堂", "台南講堂", "新竹講堂", "高雄講堂", "美國洛杉磯共修處"];

    /// <summary>下拉式選單的選項。目前的值不在選項中時（例如舊資料的「理事長」）放在最後，避免一儲存就被清掉。</summary>
    public static IReadOnlyList<string> WithCurrent(IReadOnlyList<string> options, string? current) =>
        string.IsNullOrWhiteSpace(current) || options.Contains(current) ? options : [.. options, current];

    public static string PositionName(LeaderPosition position) => position == LeaderPosition.Leader ? "組長" : "副組長";

    public static string RoleName(SystemRole role) => role switch
    {
        SystemRole.Admin => "系統管理員",
        SystemRole.Overview => "總覽管理員",
        _ => "一般成員",
    };
}

/// <summary>個人資料頁與成員資料頁共用的欄位</summary>
public class ProfileInput
{
    [Display(Name = "稱謂"), StringLength(FieldLengths.Honorific, ErrorMessage = "稱謂最多 {1} 個字。")]
    public string? Honorific { get; set; }

    [Display(Name = "會員編號"), StringLength(FieldLengths.MemberNo, ErrorMessage = "會員編號最多 {1} 個字。")]
    public string? MemberNo { get; set; }

    [Display(Name = "Email"), Required(ErrorMessage = "請輸入 Email。"), EmailAddress(ErrorMessage = "Email 格式不正確。"), StringLength(FieldLengths.Email)]
    public string Email { get; set; } = string.Empty;

    [Display(Name = "第二個 Email"), EmailAddress(ErrorMessage = "Email 格式不正確。"), StringLength(FieldLengths.Email)]
    public string? Email2 { get; set; }

    [Display(Name = "班別"), StringLength(FieldLengths.ClassInfo, ErrorMessage = "班別最多 {1} 個字。")]
    public string? ClassName { get; set; }

    [Display(Name = "親教師"), StringLength(FieldLengths.ClassInfo, ErrorMessage = "親教師最多 {1} 個字。")]
    public string? Teacher { get; set; }

    [Display(Name = "上課時間"), StringLength(FieldLengths.ClassInfo, ErrorMessage = "上課時間最多 {1} 個字。")]
    public string? ClassTime { get; set; }

    [Display(Name = "上課地點"), StringLength(FieldLengths.ClassInfo, ErrorMessage = "上課地點最多 {1} 個字。")]
    public string? ClassRoom { get; set; }

    public MemberProfile ToProfile() => new(Honorific, MemberNo, Email, Email2, ClassName, Teacher, ClassTime, ClassRoom);

    protected void Fill(AppUser user)
    {
        Honorific = user.Honorific;
        MemberNo = user.MemberNo;
        Email = user.Email ?? string.Empty;
        Email2 = user.Email2;
        ClassName = user.ClassName;
        Teacher = user.Teacher;
        ClassTime = user.ClassTime;
        ClassRoom = user.ClassRoom;
    }

    public static ProfileInput From(AppUser user)
    {
        var input = new ProfileInput();
        input.Fill(user);
        return input;
    }
}

public sealed class MemberEditInput : ProfileInput
{
    public int Id { get; set; }

    [Display(Name = "姓名"), Required(ErrorMessage = "請輸入姓名。"), StringLength(FieldLengths.DisplayName, ErrorMessage = "姓名最多 {1} 個字。")]
    public string Name { get; set; } = string.Empty;

    public static new MemberEditInput From(AppUser user)
    {
        var input = new MemberEditInput { Id = user.Id, Name = user.DisplayName };
        input.Fill(user);
        return input;
    }
}

public sealed record ProfilePage(ProfileInput Input, string Name, string? UserName, IReadOnlyList<string> Groups);

public sealed record MemberListPage(IReadOnlyList<GroupAccess> Groups, GroupAccess Group, PagedResult<MemberRow> Members, string? Search, bool Suspended, bool IsAdmin, bool CanAdjust);

public sealed record MemberDetailsPage(AppUser User, IReadOnlyList<string> Groups, bool IsAdmin, bool IsSelf, MemberLeadershipPanel? Leadership);

/// <summary>成員資料頁的「組長職務」，只有系統管理員看得到</summary>
public sealed record MemberLeadershipPanel(int UserId, string UserName, IReadOnlyList<GroupLeaders> ActiveGroups)
{
    public IEnumerable<GroupLeaders> Leading => ActiveGroups.Where(g => g.LeaderId == UserId || g.DeputyLeaderId == UserId);
}

/// <summary>加入成員的第一步：先找出是不是已經有這個人</summary>
public sealed class FindMemberInput
{
    public int GroupId { get; set; }

    [Display(Name = "姓名、登入帳號或會員編號"), Required(ErrorMessage = "請輸入姓名、登入帳號或會員編號。"), StringLength(FieldLengths.DisplayName, ErrorMessage = "最多 {1} 個字。")]
    public string Keyword { get; set; } = string.Empty;
}

public sealed class AddMemberInput
{
    public int GroupId { get; set; }

    [Display(Name = "姓名"), Required(ErrorMessage = "請輸入姓名。"), StringLength(FieldLengths.DisplayName, ErrorMessage = "姓名最多 {1} 個字。")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "稱謂"), StringLength(FieldLengths.Honorific, ErrorMessage = "稱謂最多 {1} 個字。")]
    public string? Honorific { get; set; }

    [Display(Name = "Email"), Required(ErrorMessage = "請輸入 Email，用來寄送邀請信。"), EmailAddress(ErrorMessage = "Email 格式不正確。"), StringLength(FieldLengths.Email)]
    public string Email { get; set; } = string.Empty;

    /// <summary>畫面上已經列出符合的成員，並確認都不是本人時所用的關鍵字。之後改填別的姓名，會重新檢查。</summary>
    [StringLength(FieldLengths.DisplayName)]
    public string? ConfirmedFor { get; set; }
}

/// <param name="Keyword">剛才搜尋的文字</param>
/// <param name="Matches">姓名、登入帳號或會員編號完全相符的成員</param>
public sealed record MemberSearch(string Keyword, IReadOnlyList<MemberMatch> Matches);

/// <param name="Search">還沒有搜尋時為 null</param>
public sealed record MemberAdjustPage(
    IReadOnlyList<GroupAccess> Groups, GroupAccess Group, IReadOnlyList<MemberRow> Members, AddMemberInput Input, MemberSearch? Search);

public sealed record InvitationPage(IReadOnlyList<UnregisteredRow> Members, int PendingPasswordCount, bool IsAdmin);

public sealed class CorrectEmailInput
{
    public int Id { get; set; }

    [Display(Name = "Email"), Required(ErrorMessage = "請輸入 Email。"), EmailAddress(ErrorMessage = "Email 格式不正確。"), StringLength(FieldLengths.Email)]
    public string Email { get; set; } = string.Empty;
}

public sealed record EmailListPage(IReadOnlyList<GroupAccess> Groups, GroupAccess Group, IReadOnlyList<EmailEntry> Emails);

public sealed class GroupInput
{
    public int Id { get; set; }

    [Display(Name = "組別名稱"), Required(ErrorMessage = "請輸入組別名稱。"), StringLength(FieldLengths.GroupName, ErrorMessage = "組別名稱最多 {1} 個字。")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "組長")]
    public int? LeaderId { get; set; }

    [Display(Name = "副組長")]
    public int? DeputyLeaderId { get; set; }

    [Display(Name = "組長可以增減成員")]
    public bool LeaderCanManageMembers { get; set; }

    [Display(Name = "組長可以置頂主題、刪除帖子")]
    public bool LeaderCanModerate { get; set; }

    [Display(Name = "封存這個組別")]
    public bool IsArchived { get; set; }

    public GroupSettings ToSettings() => new(Name, LeaderId, DeputyLeaderId, LeaderCanManageMembers, LeaderCanModerate, IsArchived);
}

/// <param name="CanArchive">編譯組與搬移時建立的「已封存」是系統保留組別，不能變更封存狀態</param>
public sealed record GroupEditPage(GroupInput Input, IReadOnlyList<PersonOption> People, bool CanArchive);

public sealed record PersonOption(int Id, string Label);

public sealed record TrashPage(bool ShowPosts, PagedResult<DeletedTopicRow>? Topics, PagedResult<DeletedPostRow>? Posts);

public sealed record GroupPickerModel(IReadOnlyList<GroupAccess> Groups, int SelectedId);

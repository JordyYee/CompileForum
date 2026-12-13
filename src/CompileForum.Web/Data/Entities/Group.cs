namespace CompileForum.Web.Data.Entities;

/// <summary>組別。ParentGroupId 為 null 的是最上層「編譯組」，所有登入者都看得到。</summary>
public sealed class Group
{
    public int Id { get; set; }

    public required string Name { get; set; }

    public int? ParentGroupId { get; set; }

    public Group? ParentGroup { get; set; }

    public int? LeaderId { get; set; }

    public AppUser? Leader { get; set; }

    public int? DeputyLeaderId { get; set; }

    public AppUser? DeputyLeader { get; set; }

    /// <summary>組長可否增減成員（舊 can_add_remove_member）</summary>
    public bool LeaderCanManageMembers { get; set; }

    /// <summary>組長可否置頂、刪除主題與帖子（舊 can_remove_article）</summary>
    public bool LeaderCanModerate { get; set; }

    /// <summary>封存的組別只有管理員看得到，也不能再發帖</summary>
    public bool IsArchived { get; set; }

    public ICollection<GroupMember> Members { get; } = [];
}

public sealed class GroupMember
{
    public int GroupId { get; set; }

    public Group? Group { get; set; }

    public int UserId { get; set; }

    public AppUser? User { get; set; }
}

namespace CompileForum.Web.Data.Entities;

/// <summary>可標記刪除並還原的資料</summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; set; }

    int? DeletedById { get; set; }

    DateTime? DeletedAt { get; set; }
}

/// <summary>討論主題</summary>
public sealed class Topic : ISoftDeletable
{
    public int Id { get; set; }

    public int GroupId { get; set; }

    public Group? Group { get; set; }

    public required string Subject { get; set; }

    /// <summary>經號（例如 T0310），由主題名稱自動解析，解析不出來為 null</summary>
    public string? SutraNo { get; set; }

    /// <summary>卷號，由主題名稱自動解析，解析不出來為 null</summary>
    public int? VolumeNo { get; set; }

    public int? CreatedById { get; set; }

    public AppUser? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>最後回覆人；還沒有回覆時為 null</summary>
    public int? LastReplyById { get; set; }

    public AppUser? LastReplyBy { get; set; }

    public DateTime LastPostAt { get; set; }

    public int ReplyCount { get; set; }

    /// <summary>置頂順序，數字小的在前；null 表示沒有置頂</summary>
    public int? PinOrder { get; set; }

    public bool IsDeleted { get; set; }

    public int? DeletedById { get; set; }

    public DateTime? DeletedAt { get; set; }

    public ICollection<Post> Posts { get; } = [];
}

/// <summary>帖子。每個主題的第一則是主文，其餘是回覆。</summary>
public sealed class Post : ISoftDeletable
{
    public int Id { get; set; }

    public int TopicId { get; set; }

    public Topic? Topic { get; set; }

    /// <summary>null 表示舊系統中已找不到發文者</summary>
    public int? AuthorId { get; set; }

    public AppUser? Author { get; set; }

    public required string Content { get; set; }

    public DateTime CreatedAt { get; set; }

    public bool IsDeleted { get; set; }

    public int? DeletedById { get; set; }

    public DateTime? DeletedAt { get; set; }

    public ICollection<Attachment> Attachments { get; } = [];
}

/// <summary>附件。PostId 為 null 表示已上傳但還沒送出，逾時會自動清除。</summary>
public sealed class Attachment
{
    public int Id { get; set; }

    public int? PostId { get; set; }

    public Post? Post { get; set; }

    public required string OriginalFileName { get; set; }

    /// <summary>相對於根目錄的路徑。舊檔的根目錄是 LegacyUploadPath，新檔是 StoragePath。</summary>
    public required string RelativePath { get; set; }

    public bool IsLegacy { get; set; }

    public long FileSize { get; set; }

    public int? UploadedById { get; set; }

    public AppUser? UploadedBy { get; set; }

    public DateTime UploadedAt { get; set; }
}

/// <summary>主題閱讀紀錄，用來判斷「未讀」</summary>
public sealed class TopicRead
{
    public int TopicId { get; set; }

    public int UserId { get; set; }

    public DateTime LastReadAt { get; set; }
}

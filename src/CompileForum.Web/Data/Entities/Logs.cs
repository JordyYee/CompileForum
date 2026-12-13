namespace CompileForum.Web.Data.Entities;

public sealed class LoginLog
{
    public long Id { get; set; }

    public int UserId { get; set; }

    public DateTime LoginAt { get; set; }

    public string? IpAddress { get; set; }
}

/// <summary>稽核紀錄（SEC-LOG-05）。應用程式帳號只能新增與查詢，不能修改或刪除。</summary>
public sealed class AuditLog
{
    public long Id { get; set; }

    public DateTime OccurredAt { get; set; }

    /// <summary>操作者；登入失敗等無法確認身分時為 null</summary>
    public int? ActorId { get; set; }

    public string? IpAddress { get; set; }

    public required string Action { get; set; }

    public string? TargetType { get; set; }

    public int? TargetId { get; set; }

    public bool Succeeded { get; set; }

    public string? Detail { get; set; }
}

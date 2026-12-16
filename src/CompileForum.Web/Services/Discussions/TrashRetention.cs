namespace CompileForum.Web.Services.Discussions;

/// <summary>已刪除項目的保留期限</summary>
/// <param name="ExpiresAt">到這個時間就會永久刪除</param>
/// <param name="DaysLeft">剩餘天數，不足一天以一天計；0 表示已到期，等候清除</param>
public sealed record TrashRetention(DateTime ExpiresAt, int DaysLeft)
{
    public const int Months = 6;
    public const int WarningDays = 7;

    public bool IsNearExpiry => DaysLeft <= WarningDays;

    /// <summary>沒有刪除時間的項目不會自動清除，回傳 null</summary>
    public static TrashRetention? For(DateTime? deletedAt, DateTime now)
    {
        if (deletedAt is not { } time)
        {
            return null;
        }

        var expiresAt = time.AddMonths(Months);
        return new TrashRetention(expiresAt, Math.Max(0, (int)Math.Ceiling((expiresAt - now).TotalDays)));
    }
}

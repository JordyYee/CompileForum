namespace CompileForum.Web.Infrastructure;

/// <summary>個人資料的遮罩顯示</summary>
public static class PersonalData
{
    /// <summary>abcdef@example.com → ab***@example.com</summary>
    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "（未填）";
        }

        var at = email.IndexOf('@');
        return at <= 0 ? "***" : string.Concat(email.AsSpan(0, Math.Min(2, at - 1)), "***", email.AsSpan(at));
    }
}

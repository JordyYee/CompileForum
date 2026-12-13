using System.Globalization;
using System.Text.RegularExpressions;

namespace CompileForum.Migrator;

/// <summary>
/// 開發環境用的遮罩：登入帳號、Email、電話換成假資料，避免測試時寄信或聯絡到真實成員。
/// 姓名與會員編號依專案負責人的決定保留真實資料，見 SECURITY_BOUNDARY.md 的 EX-2026-004。
/// </summary>
public static partial class DataMasker
{
    public static string UserName(int userId) => string.Create(CultureInfo.InvariantCulture, $"user{userId:0000}");

    public static string Email(int userId) => string.Create(CultureInfo.InvariantCulture, $"user{userId:0000}@example.com");

    public static string Text(string text) =>
        PhonePattern().Replace(EmailPattern().Replace(text, "○○○@example.com"), "0000-000-000");

    [GeneratedRegex(@"[A-Za-z0-9Ａ-Ｚａ-ｚ０-９._%+\-]+[@＠][A-Za-z0-9Ａ-Ｚａ-ｚ０-９.．\-]+[.．][A-Za-zＡ-Ｚａ-ｚ]{2,}")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"(?<!\d)(?:09\d{2}[-\s]?\d{3}[-\s]?\d{3}|\(?0[2-8]\)?[-\s]?\d{3,4}[-\s]?\d{4})(?!\d)")]
    private static partial Regex PhonePattern();
}

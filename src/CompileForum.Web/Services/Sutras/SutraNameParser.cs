using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CompileForum.Web.Services.Sutras;

/// <summary>從檔名或主題名稱解析出來的經號、經名、卷號</summary>
/// <param name="SutraNo">經號，例如 T0310、T1998A、C1001</param>
/// <param name="Title">經名，例如 大寶積經</param>
/// <param name="VolumeNo">卷號；主題名稱沒有寫卷號時為 null</param>
public sealed record SutraName(string SutraNo, string Title, int? VolumeNo)
{
    /// <summary>開新主題時建議的名稱，格式與現有主題相同，例如 T0310大寶積經042</summary>
    public string ToSubject() =>
        VolumeNo is { } volume
            ? string.Create(CultureInfo.InvariantCulture, $"{SutraNo}{Title}{volume:000}")
            : SutraNo + Title;
}

/// <summary>
/// 解析兩種常見寫法：<c>T0310_042_大寶積經…</c> 與 <c>T0310大寶積經042…</c>。
/// 開頭的「(組合字)」、全形字母與數字、漏寫的 T 會自動處理。
/// </summary>
public static partial class SutraNameParser
{
    private const int RegexTimeoutMs = 1000;

    public static SutraName? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var normalized = LeadingBrackets().Replace(ToHalfWidth(text).Trim(), string.Empty);
        var match = UnderscoreStyle().Match(normalized);
        if (!match.Success)
        {
            match = CompactStyle().Match(normalized);
        }

        if (!match.Success)
        {
            match = TitleOnlyStyle().Match(normalized);
        }

        return match.Success ? Build(match) : null;
    }

    private static SutraName? Build(Match match)
    {
        var letter = match.Groups["letter"].Value.ToUpperInvariant();
        var title = TrailingVolumeWord().Replace(match.Groups["title"].Value.Trim(), string.Empty);
        if (title.Length == 0 || (letter.Length == 0 && title[0] is '年' or '月' or '.'))
        {
            return null; // 「2026年度…」這類是年份，不是經號
        }

        var sutraNo = (letter.Length == 0 ? "T" : letter)
            + match.Groups["number"].Value.PadLeft(4, '0')
            + match.Groups["suffix"].Value.ToUpperInvariant();
        int? volume = int.TryParse(match.Groups["volume"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v
            : null;
        return new SutraName(sutraNo, title, volume);
    }

    /// <summary>全形英數與符號轉成半形（Ｔ０３１０ → T0310），中文字不變</summary>
    private static string ToHalfWidth(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            builder.Append(ch switch
            {
                '　' => ' ',
                '╴' or '＿' => '_',
                >= '！' and <= '～' => (char)(ch - 0xFEE0),
                _ => ch,
            });
        }

        return builder.ToString();
    }

    [GeneratedRegex(@"^(?:\s*(?:\([^)]*\)|\[[^\]]*\]|【[^】]*】))+\s*", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex LeadingBrackets();

    // T0310_042_大寶積經
    [GeneratedRegex(@"^(?:(?<letter>[A-Za-z])(?<number>\d{1,4})|(?<number>\d{4}))(?<suffix>[A-Za-z])?[_\-\s]+(?<volume>\d{1,3})[_\-\s]*(?<title>[^\d_\-\s.(][^\d_\-.(]*)", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex UnderscoreStyle();

    // T0310大寶積經042
    [GeneratedRegex(@"^(?:(?<letter>[A-Za-z])(?<number>\d{1,4})|(?<number>\d{4}))(?<suffix>[A-Za-z])?[_\s]*(?<title>[^\d_\-\sA-Za-z][^\d]*?)[_\s]*(?<volume>\d{1,3})(?!\d)", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex CompactStyle();

    // T0577佛說大乘流轉諸有經（主題名稱沒有寫卷號）
    [GeneratedRegex(@"^(?:(?<letter>[A-Za-z])(?<number>\d{1,4})|(?<number>\d{4}))(?<suffix>[A-Za-z])?[_\s]*(?<title>[^\d_\-\sA-Za-z.(][^\d_\-.(]*)", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex TitleOnlyStyle();

    [GeneratedRegex(@"\s*[卷第]+\s*$", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex TrailingVolumeWord();
}

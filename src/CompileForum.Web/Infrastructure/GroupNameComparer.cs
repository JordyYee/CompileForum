using System.Globalization;
using System.Text;

namespace CompileForum.Web.Infrastructure;

/// <summary>組別名稱排序：「第二…」排在「第十…」前面，與舊網站的順序習慣一致</summary>
public sealed class GroupNameComparer : IComparer<string>
{
    private const string Digits = "零一二三四五六七八九";

    public static readonly GroupNameComparer Instance = new();

    private static readonly CompareInfo Compare = CultureInfo.GetCultureInfo("zh-TW").CompareInfo;

    int IComparer<string>.Compare(string? x, string? y) =>
        Compare.Compare(ToSortKey(x ?? string.Empty), ToSortKey(y ?? string.Empty), CompareOptions.None);

    /// <summary>把連續的國字數字與阿拉伯數字都換成三位數，再用一般規則排序</summary>
    internal static string ToSortKey(string name)
    {
        var builder = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length;)
        {
            var start = i;
            while (i < name.Length && (Digits.Contains(name[i]) || name[i] == '十' || char.IsAsciiDigit(name[i])))
            {
                i++;
            }

            if (i > start)
            {
                builder.Append(ParseNumber(name[start..i]).ToString("000", CultureInfo.InvariantCulture));
            }
            else
            {
                builder.Append(name[i++]);
            }
        }

        return builder.ToString();
    }

    private static int ParseNumber(string text)
    {
        var total = 0;
        var current = 0;
        foreach (var ch in text)
        {
            if (ch == '十')
            {
                total += (current == 0 ? 1 : current) * 10;
                current = 0;
            }
            else
            {
                var digit = char.IsAsciiDigit(ch) ? ch - '0' : Digits.IndexOf(ch);
                current = Math.Min((current * 10) + digit, 100_000);
            }
        }

        return total + current;
    }
}

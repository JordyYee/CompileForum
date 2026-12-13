using System.Globalization;

namespace CompileForum.Migrator;

/// <summary>舊網站存放附件的規則（Propose.aspx.cs、Reply.aspx.cs）</summary>
public static class LegacyFile
{
    /// <summary>實體檔名是「編號_原始檔名」，編號不足三位補 0。遮罩時也不能改，否則對不到實體檔案。</summary>
    public static string RelativePath(int id, string fileName) => string.Create(CultureInfo.InvariantCulture, $"{id:000}_{fileName}");
}

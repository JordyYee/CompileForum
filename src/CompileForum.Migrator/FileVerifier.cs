using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;

namespace CompileForum.Migrator;

/// <summary>逐筆確認舊附件在 upload 資料夾中有對應的實體檔案，列出缺少的清單（規劃 9.3 步驟 2）</summary>
public static class FileVerifier
{
    public static async Task<int> RunAsync(string targetConnection, string uploadPath, string outputFolder)
    {
        if (!Directory.Exists(uploadPath))
        {
            Console.Error.WriteLine("找不到 upload 資料夾：" + uploadPath);
            return 2;
        }

        // 一次讀出全部檔名與大小，比逐筆詢問磁碟快很多
        var files = new DirectoryInfo(uploadPath).EnumerateFiles().ToDictionary(f => f.Name, f => f.Length, StringComparer.OrdinalIgnoreCase);
        await using var connection = new SqlConnection(targetConnection);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            """
            select a.Id, a.RelativePath, a.FileSize, t.Subject, p.CreatedAt
            from Attachments a join Posts p on p.Id = a.PostId join Topics t on t.Id = p.TopicId
            where a.IsLegacy = 1 order by a.Id
            """, connection) { CommandTimeout = 0 };
        await using var reader = await command.ExecuteReaderAsync();

        var report = new StringBuilder("附件編號,檔名,問題,主題,發帖時間\r\n");
        int total = 0, missing = 0, sizeDiffers = 0;
        while (await reader.ReadAsync())
        {
            total++;
            var name = reader.GetString(1);
            string? problem = null;
            if (!files.TryGetValue(name, out var size))
            {
                missing++;
                problem = "缺少檔案";
            }
            else if (size != reader.GetInt64(2))
            {
                sizeDiffers++;
                problem = "大小與紀錄不同";
            }

            if (problem is not null)
            {
                report.Append(CultureInfo.InvariantCulture, $"{reader.GetInt32(0)},{Csv.Field(name)},{problem},{Csv.Field(reader.GetString(3))},{reader.GetDateTime(4):yyyy-MM-dd HH:mm}\r\n");
            }
        }

        Directory.CreateDirectory(outputFolder);
        var path = Path.Combine(outputFolder, "附件核對清單.csv");
        await File.WriteAllTextAsync(path, report.ToString(), new UTF8Encoding(true));
        Console.WriteLine($"附件 {total:N0} 筆：缺少檔案 {missing:N0}，大小不同 {sizeDiffers:N0}。清單：{Path.GetFullPath(path)}");
        return missing == 0 ? 0 : 1;
    }
}

internal static class Csv
{
    /// <summary>加上引號；公式開頭的字元前面補單引號，避免被 Excel 執行</summary>
    public static string Field(string value)
    {
        var safe = value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" + value : value;
        return "\"" + safe.Replace("\"", "\"\"").ReplaceLineEndings(" ") + "\"";
    }
}

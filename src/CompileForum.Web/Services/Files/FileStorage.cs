using System.Globalization;
using System.Text;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using Microsoft.Extensions.Options;

namespace CompileForum.Web.Services.Files;

/// <summary>資料夾索引的一列，讓網站停用時仍能從資料夾找到檔案</summary>
public sealed record StoredFileIndexEntry(int AttachmentId, string RelativePath, string OriginalFileName, string GroupName, string Subject, string UploadedBy, DateTime UploadedAt);

/// <summary>
/// 實體檔案的存取。新檔以亂數命名、依年月分資料夾（SEC-FILE-03），
/// 每個月份資料夾有一份「檔案索引.csv」對照原始檔名。舊 upload 資料夾只讀取，不寫入。
/// </summary>
public sealed class FileStorage(IOptions<FileStorageOptions> options, TimeProvider clock, ILogger<FileStorage> logger)
{
    public const string IndexFileName = "檔案索引.csv";
    private static readonly SemaphoreSlim IndexLock = new(1, 1);
    private readonly FileStorageOptions _options = options.Value;

    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken ct)
    {
        var folder = clock.GetLocalNow().ToString("yyyy/MM", CultureInfo.InvariantCulture).Replace('/', Path.DirectorySeparatorChar);
        var relativePath = Path.Combine(folder, Guid.NewGuid().ToString("N") + extension.ToLowerInvariant());
        var fullPath = ResolveInside(_options.StoragePath, relativePath)
            ?? throw new InvalidOperationException("產生的儲存路徑不在允許的資料夾內。");
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        try
        {
            await using var target = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await content.CopyToAsync(target, ct);
        }
        catch
        {
#pragma warning disable CA3003 // fullPath 已由 ResolveInside 檢查，分析器無法辨識，見 SECURITY_BOUNDARY.md 的 EX-2026-001
            File.Delete(fullPath); // 傳輸中斷時不留下不完整的檔案
#pragma warning restore CA3003
            throw;
        }

        return relativePath;
    }

    /// <summary>取得附件的完整路徑；路徑不合法或檔案不存在時回傳 null</summary>
    public string? FindExisting(Attachment attachment)
    {
        var root = attachment.IsLegacy ? _options.LegacyUploadPath : _options.StoragePath;
        var fullPath = ResolveInside(root, attachment.RelativePath);
#pragma warning disable CA3003 // 同上，EX-2026-001
        return fullPath is not null && File.Exists(fullPath) ? fullPath : null;
#pragma warning restore CA3003
    }

    /// <summary>刪除還沒送出的上傳檔。已送出的附件與舊檔不會經過這裡。</summary>
    public void DeleteStaged(Attachment attachment)
    {
        if (attachment.IsLegacy || attachment.PostId is not null)
        {
            throw new InvalidOperationException("只能刪除尚未送出的上傳檔。");
        }

        if (ResolveInside(_options.StoragePath, attachment.RelativePath) is { } fullPath)
        {
            File.Delete(fullPath);
        }
    }

    /// <summary>附加到月份資料夾的索引。索引只是備援，寫入失敗不影響發帖。</summary>
    public async Task AppendIndexAsync(IReadOnlyCollection<StoredFileIndexEntry> entries)
    {
        await IndexLock.WaitAsync();
        try
        {
            foreach (var folder in entries.GroupBy(e => Path.GetDirectoryName(e.RelativePath) ?? string.Empty))
            {
                if (ResolveInside(_options.StoragePath, Path.Combine(folder.Key, IndexFileName)) is not { } path)
                {
                    logger.LogWarning("索引路徑不在允許的資料夾內，略過附件編號 {AttachmentIds}", folder.Select(e => e.AttachmentId));
                    continue;
                }

                var text = new StringBuilder();
                if (!File.Exists(path))
                {
                    text.AppendLine("附件編號,儲存檔名,原始檔名,組別,主題,上傳者,上傳時間");
                }

                foreach (var e in folder)
                {
                    text.AppendJoin(',', e.AttachmentId, Csv(Path.GetFileName(e.RelativePath)), Csv(e.OriginalFileName), Csv(e.GroupName), Csv(e.Subject), Csv(e.UploadedBy), e.UploadedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).AppendLine();
                }

                await File.AppendAllTextAsync(path, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "寫入檔案索引失敗，附件編號 {AttachmentIds}", entries.Select(e => e.AttachmentId));
        }
        finally
        {
            IndexLock.Release();
        }
    }

    /// <summary>SEC-FILE-05：正規化後必須仍在根目錄內，否則回傳 null</summary>
    internal static string? ResolveInside(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(root) || relativePath.Contains('\0'))
        {
            return null;
        }

        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
        return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) ? fullPath : null;
    }

    /// <summary>加上引號；開頭是 = + - @ 的內容前面補單引號，避免被 Excel 當成公式執行</summary>
    private static string Csv(string value)
    {
        var safe = value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" + value : value;
        return "\"" + safe.Replace("\"", "\"\"").ReplaceLineEndings(" ") + "\"";
    }
}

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
/// 每個月份資料夾有一份「檔案索引.csv」對照原始檔名。不會寫入舊 upload 資料夾，
/// 只有刪除與還原帖子時會搬動裡面的檔案，檔名不變。
/// </summary>
public sealed class FileStorage(IOptions<FileStorageOptions> options, TimeProvider clock, ILogger<FileStorage> logger)
{
    public const string IndexFileName = "檔案索引.csv";

    /// <summary>已刪除帖子的附件存放處，與 upload 資料夾在同一層，裡面的相對路徑和原本相同</summary>
    public const string TrashFolderName = "WaitToDelete";

    private static readonly SemaphoreSlim IndexLock = new(1, 1);
    private readonly FileStorageOptions _options = options.Value;

    /// <summary>刪除、還原與永久刪除不可同時搬動檔案</summary>
    public SemaphoreSlim TrashLock { get; } = new(1, 1);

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
        var fullPath = ResolveInside(RootOf(attachment), attachment.RelativePath);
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

    /// <summary>帖子刪除後，把附件移到 WaitToDelete。檔案不存在視為成功；被占用或沒有權限時回傳 false。</summary>
    public bool MoveToTrash(Attachment attachment) => Move(attachment, FilePath(attachment), TrashPath(attachment));

    /// <summary>還原帖子前，把附件移回原本的位置。回傳值同 MoveToTrash。</summary>
    public bool MoveBack(Attachment attachment) => Move(attachment, TrashPath(attachment), FilePath(attachment));

    /// <summary>從硬碟永久刪除附件，WaitToDelete 和原本的位置都會檢查。只能用在已刪除的帖子。</summary>
    public bool DeletePermanently(Attachment attachment)
    {
        try
        {
            foreach (var path in new[] { TrashPath(attachment), FilePath(attachment) })
            {
                if (path is not null && File.Exists(path))
                {
                    // 舊檔案可能帶有「唯讀」屬性，不先取消會無法刪除
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "無法刪除附件 {AttachmentId} 的檔案", attachment.Id);
            return false;
        }
    }

    private bool Move(Attachment attachment, string? source, string? target)
    {
        if (source is null || target is null || !File.Exists(source))
        {
            return true;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(source, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "無法搬移附件 {AttachmentId} 的檔案", attachment.Id);
            return false;
        }
    }

    private string RootOf(Attachment attachment) => attachment.IsLegacy ? _options.LegacyUploadPath : _options.StoragePath;

    private string? FilePath(Attachment attachment) => ResolveInside(RootOf(attachment), attachment.RelativePath);

    private string? TrashPath(Attachment attachment) =>
        Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(RootOf(attachment))) is { Length: > 0 } parent
            ? ResolveInside(Path.Combine(parent, TrashFolderName), attachment.RelativePath)
            : null;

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

    /// <summary>永久刪除附件前，移除月份索引裡對應的列。索引被開啟（例如 Excel）而無法寫入時回傳 false。</summary>
    public async Task<bool> RemoveFromIndexAsync(IReadOnlyCollection<Attachment> attachments)
    {
        await IndexLock.WaitAsync();
        try
        {
            foreach (var folder in attachments.Where(a => !a.IsLegacy).GroupBy(a => Path.GetDirectoryName(a.RelativePath) ?? string.Empty))
            {
                if (ResolveInside(_options.StoragePath, Path.Combine(folder.Key, IndexFileName)) is not { } path || !File.Exists(path))
                {
                    continue;
                }

                // 每個附件固定一列，開頭是附件編號。用 Latin1 讀寫可以原樣保留其他列的位元組，索引曾用其他編碼另存也不會變成亂碼
                var prefixes = folder.Select(a => a.Id.ToString(CultureInfo.InvariantCulture) + ",").ToList();
                var lines = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(path)).Split('\n');
                var kept = lines.Where(line => !prefixes.Exists(p => line.StartsWith(p, StringComparison.Ordinal))).ToList();
                if (kept.Count == lines.Length)
                {
                    continue;
                }

                // 先寫到暫存檔再取代，中途停止也不會留下不完整的索引
                var temporary = path + ".tmp";
                await File.WriteAllBytesAsync(temporary, Encoding.Latin1.GetBytes(string.Join('\n', kept)));
                File.Move(temporary, path, overwrite: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "無法更新檔案索引，附件編號 {AttachmentIds}", attachments.Select(a => a.Id));
            return false;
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

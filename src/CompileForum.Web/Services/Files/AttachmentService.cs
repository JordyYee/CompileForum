using CompileForum.Web.Data;
using CompileForum.Web.Data.Configurations;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CompileForum.Web.Services.Files;

/// <summary>
/// 附件分兩步處理：先逐一上傳（PostId 為 null），送出帖子時再關聯到帖子。
/// 每個檔案各自上傳，失敗的可以單獨重傳。
/// </summary>
public sealed class AttachmentService(AppDbContext db, FileStorage storage, IOptions<FileStorageOptions> options, TimeProvider clock)
{
    /// <summary>每人最多可同時保留多少個還沒送出的檔案，避免塞滿磁碟</summary>
    private const int MaxStagedPerUser = 300;

    private readonly FileStorageOptions _options = options.Value;

    public async Task<OperationResult<Attachment>> StageAsync(IFormFile file, int userId, CancellationToken ct)
    {
        var fileName = CleanFileName(file.FileName);
        var extension = Path.GetExtension(fileName);
        if (Validate(file, fileName, extension) is { } error)
        {
            return OperationResult.Failure<Attachment>(error);
        }

        if (await db.Attachments.CountAsync(a => a.PostId == null && a.UploadedById == userId, ct) >= MaxStagedPerUser)
        {
            return OperationResult.Failure<Attachment>("尚未送出的檔案太多，請先送出或移除後再上傳。");
        }

        await using var content = file.OpenReadStream();
        if (!await FileTypeValidator.HasValidContentAsync(content, extension, ct))
        {
            return OperationResult.Failure<Attachment>($"檔案內容與副檔名 {extension} 不符，請確認檔案可以正常開啟。");
        }

        var attachment = new Attachment
        {
            OriginalFileName = fileName,
            RelativePath = await storage.SaveAsync(content, extension, ct),
            FileSize = file.Length,
            UploadedById = userId,
            UploadedAt = clock.GetLocalNow().DateTime,
        };
        db.Attachments.Add(attachment);
        await db.SaveChangesAsync(CancellationToken.None);
        return OperationResult.Success(attachment);
    }

    public async Task<bool> RemoveStagedAsync(int attachmentId, int userId, CancellationToken ct)
    {
        var attachment = await db.Attachments.FirstOrDefaultAsync(
            a => a.Id == attachmentId && a.PostId == null && a.UploadedById == userId, ct);
        if (attachment is null)
        {
            return false;
        }

        db.Attachments.Remove(attachment);
        await db.SaveChangesAsync(ct);
        storage.DeleteStaged(attachment);
        return true;
    }

    /// <summary>取得準備送出的檔案。只能使用自己上傳、而且還沒送出的檔案（SEC-AZ-03）。</summary>
    public async Task<OperationResult<List<Attachment>>> GetStagedAsync(IReadOnlyCollection<int> ids, int userId, CancellationToken ct)
    {
        var distinctIds = ids.Distinct().ToList();
        if (distinctIds.Count > _options.MaxFilesPerSubmit)
        {
            return OperationResult.Failure<List<Attachment>>($"一次最多 {_options.MaxFilesPerSubmit} 個檔案。");
        }

        if (distinctIds.Count == 0)
        {
            return OperationResult.Success(new List<Attachment>());
        }

        var attachments = await db.Attachments
            .Where(a => distinctIds.Contains(a.Id) && a.PostId == null && a.UploadedById == userId)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        if (attachments.Count != distinctIds.Count)
        {
            return OperationResult.Failure<List<Attachment>>("部分檔案已經送出或已逾時清除，請重新上傳。");
        }

        return attachments.Sum(a => a.FileSize) > _options.MaxTotalSizeBytes
            ? OperationResult.Failure<List<Attachment>>($"附件合計超過 {_options.MaxTotalSizeMb} MB，請移除部分檔案，或分次送出。")
            : OperationResult.Success(attachments);
    }

    /// <summary>清除超過期限還沒送出的檔案</summary>
    public async Task<int> CleanUpStagedAsync(TimeSpan olderThan, CancellationToken ct)
    {
        var limit = clock.GetLocalNow().DateTime - olderThan;
        var expired = await db.Attachments.Where(a => a.PostId == null && a.UploadedAt < limit).Take(500).ToListAsync(ct);
        db.Attachments.RemoveRange(expired);
        await db.SaveChangesAsync(ct);
        expired.ForEach(storage.DeleteStaged);
        return expired.Count;
    }

    private string? Validate(IFormFile file, string fileName, string extension)
    {
        if (fileName.Length is 0 or > FieldLengths.FileName)
        {
            return $"檔名不可空白，也不可超過 {FieldLengths.FileName} 個字。";
        }

        if (file.Length == 0)
        {
            return "檔案是空的。";
        }

        if (file.Length > _options.MaxFileSizeBytes)
        {
            return $"檔案超過 {_options.MaxFileSizeMb} MB。";
        }

        return _options.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase) && FileTypeValidator.IsKnownExtension(extension)
            ? null
            : $"不接受 {(extension.Length == 0 ? "沒有副檔名" : extension)} 的檔案。";
    }

    /// <summary>只保留檔名部分並去除控制字元。這個名稱只用來顯示與下載，不會成為磁碟上的路徑。</summary>
    private static string CleanFileName(string fileName)
    {
        var name = fileName[(fileName.LastIndexOfAny(['\\', '/']) + 1)..];
        return string.Concat(name.Where(c => !char.IsControl(c))).Trim().TrimEnd('.');
    }
}

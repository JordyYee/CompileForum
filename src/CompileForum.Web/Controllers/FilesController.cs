using System.IO.Compression;
using System.Net.Mime;
using System.Text;
using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Services.Files;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace CompileForum.Web.Controllers;

/// <summary>附件下載。每次下載都檢查權限，一律以附件方式傳送（SEC-FILE-06）。</summary>
public sealed class FilesController(
    AppDbContext db,
    FileStorage storage,
    AuditService audit,
    IAccessService accessService,
    ILogger<FilesController> logger) : ForumController(accessService)
{
    [HttpGet]
    public async Task<IActionResult> Download(int id, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var attachment = await db.Attachments.AsNoTracking()
            .Include(a => a.Post!.Topic)
            .FirstOrDefaultAsync(a => a.Id == id, ct);
        if (attachment?.Post?.Topic is not { } topic || access.FindGroup(topic.GroupId) is null)
        {
            return NotFound();
        }

        if (storage.FindExisting(attachment) is not { } path)
        {
            await ReportMissingAsync(attachment);
            return FileMissing();
        }

        await audit.WriteAsync(AuditActions.FileDownloaded, nameof(Attachment), attachment.Id);
        return PhysicalFile(path, MediaTypeNames.Application.Octet, attachment.OriginalFileName, enableRangeProcessing: true);
    }

    /// <summary>把一則帖子的全部附件打包下載。邊壓縮邊傳送，不在伺服器產生暫存檔。</summary>
    [HttpGet]
    public async Task<IActionResult> Zip(int id, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var post = await db.Posts.AsNoTracking()
            .Include(p => p.Topic)
            .Include(p => p.Attachments.OrderBy(a => a.Id))
            .FirstOrDefaultAsync(p => p.Id == id, ct);
        if (post?.Topic is not { } topic || access.FindGroup(topic.GroupId) is null || post.Attachments.Count == 0)
        {
            return NotFound();
        }

        var files = new List<(Attachment Attachment, string Path)>();
        var missing = new List<Attachment>();
        foreach (var attachment in post.Attachments)
        {
            if (storage.FindExisting(attachment) is { } path)
            {
                files.Add((attachment, path));
            }
            else
            {
                await ReportMissingAsync(attachment);
                missing.Add(attachment);
            }
        }

        if (files.Count == 0)
        {
            return FileMissing();
        }

        await audit.WriteAsync(AuditActions.FileZipDownloaded, nameof(Post), post.Id, "附件 " + string.Join(',', files.Select(f => f.Attachment.Id)));
        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(ToSafeFileName(topic.Subject) + ".zip");
        Response.Headers.ContentDisposition = disposition.ToString();
        Response.ContentType = MediaTypeNames.Application.Zip;

        // 壓縮元件結束每個檔案時會同步寫出最後一小段，Response.Body 不允許，因此改用 BodyWriter
        await WriteZipAsync(Response.BodyWriter.AsStream(), files, missing, ct);
        return new EmptyResult();
    }

    private static async Task WriteZipAsync(Stream output, List<(Attachment Attachment, string Path)> files, List<Attachment> missing, CancellationToken ct)
    {
        await using var archive = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8, ct);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (attachment, path) in files)
        {
            var entry = archive.CreateEntry(UniqueName(ToSafeFileName(attachment.OriginalFileName), usedNames), CompressionLevel.Fastest);
            entry.LastWriteTime = new DateTimeOffset(attachment.UploadedAt);
            await using var target = await entry.OpenAsync(ct);
            await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            await source.CopyToAsync(target, ct);
        }

        if (missing.Count > 0)
        {
            var note = archive.CreateEntry(UniqueName("缺少的檔案.txt", usedNames));
            await using var target = await note.OpenAsync(ct);
            var text = "以下檔案不存在，請聯絡管理員：\r\n" + string.Join("\r\n", missing.Select(m => $"{m.Id} {m.OriginalFileName}"));
            await target.WriteAsync(new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray(), ct);
        }
    }

    private async Task ReportMissingAsync(Attachment attachment)
    {
        logger.LogError("附件 {AttachmentId} 的實體檔案不存在", attachment.Id);
        await audit.WriteAsync(AuditActions.FileMissing, nameof(Attachment), attachment.Id, succeeded: false);
    }

    private ViewResult FileMissing()
    {
        Response.StatusCode = StatusCodes.Status404NotFound;
        return View("Missing");
    }

    /// <summary>同名附件加上編號，壓縮檔內不會互相覆蓋</summary>
    private static string UniqueName(string name, HashSet<string> used)
    {
        var candidate = name;
        for (var i = 2; !used.Add(candidate); i++)
        {
            candidate = $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
        }

        return candidate;
    }

    /// <summary>去除檔名不允許的字元與路徑分隔，解壓縮時不會寫到其他資料夾</summary>
    private static string ToSafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = string.Concat(name.Select(c => invalid.Contains(c) ? '_' : c)).Trim().Trim('.');
        return safe.Length == 0 ? "附件" : safe.Length > 120 && Path.GetExtension(safe).Length == 0 ? safe[..120] : safe;
    }
}

using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Files;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CompileForum.Web.Controllers;

/// <summary>單一檔案的上傳與移除。檔案先暫存，送出帖子時才正式成為附件。</summary>
public sealed class UploadsController(AttachmentService attachments, IAccessService accessService) : ForumController(accessService)
{
    [HttpPost, UploadSizeLimit, EnableRateLimiting(RateLimits.Upload)]
    public async Task<IActionResult> Create(IFormFile? file, CancellationToken ct)
    {
        if (file is null)
        {
            return BadRequest(new { error = "沒有收到檔案，或檔案超過大小上限。" });
        }

        var access = await GetAccessAsync(ct);
        var result = await attachments.StageAsync(file, access.UserId, ct);
        return result.Succeeded
            ? Json(new { id = result.Value.Id, name = result.Value.OriginalFileName, size = result.Value.FileSize })
            : BadRequest(new { error = result.Error });
    }

    /// <summary>只能移除自己上傳、而且還沒送出的檔案</summary>
    [HttpPost]
    public async Task<IActionResult> Remove(int id, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        return await attachments.RemoveStagedAsync(id, access.UserId, ct) ? NoContent() : NotFound();
    }
}

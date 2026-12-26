using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Members;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Controllers;

/// <summary>尚未報到的成員：重寄邀請信、更正 Email、刪除。組長只能處理自己可以增減成員的組別。</summary>
public sealed class InvitationsController(
    AppDbContext db,
    MemberQueries queries,
    MembershipService membership,
    AuditService audit,
    IAccessService accessService) : ForumController(accessService)
{
    /// <summary>一次寄出的通知信數量，避免超過郵件服務的每日上限</summary>
    private const int NoticeBatchSize = 100;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (GetScope(access) is not { } scope)
        {
            return NotFound();
        }

        var rows = await queries.ListUnregisteredAsync(access.IsAdmin ? null : scope, ct);
        await audit.WriteAsync(AuditActions.MemberListViewed, detail: $"未報到成員，{rows.Count} 人");
        var pending = access.IsAdmin ? await membership.CountPendingPasswordAsync(ct) : 0;
        return View(new InvitationPage(rows, pending, access.IsAdmin));
    }

    [HttpPost]
    public async Task<IActionResult> Resend(int id, CancellationToken ct)
    {
        if (await FindUnregisteredAsync(id, ct) is not { } user)
        {
            return NotFound();
        }

        await membership.ResendInvitationAsync(user);
        this.FlashSuccess($"給「{user.DisplayName}」的邀請信會在幾分鐘內寄出。");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> CorrectEmail(CorrectEmailInput input, CancellationToken ct)
    {
        if (await FindUnregisteredAsync(input.Id, ct) is not { } user)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            this.FlashError("Email 格式不正確，沒有變更。");
            return RedirectToAction(nameof(Index));
        }

        await membership.CorrectEmailAsync(user, input.Email, ct);
        await membership.ResendInvitationAsync(user);
        this.FlashSuccess($"已更正「{user.DisplayName}」的 Email，並重新寄出邀請信。");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        if (await FindUnregisteredAsync(id, ct) is not { } user)
        {
            return NotFound();
        }

        this.Flash(await membership.DeleteUnregisteredAsync(user, ct), $"已刪除尚未報到的成員「{user.DisplayName}」。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>系統上線後，分批通知既有成員設定新密碼</summary>
    [HttpPost, Authorize(Policy = Policies.SystemAdmin), RequireRecentPassword]
    public async Task<IActionResult> NotifyNewPassword(CancellationToken ct)
    {
        var count = await membership.SendNewPasswordNoticesAsync(NoticeBatchSize, ct);
        this.FlashSuccess($"已排入 {count} 封通知信，會依序寄出。請等候幾分鐘，重新整理頁面確認剩餘人數後再寄下一批。");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>可處理的組別；沒有任何權限時回傳 null</summary>
    private static List<int>? GetScope(UserAccess access)
    {
        var ids = access.ManageableGroups.Select(g => g.Id).ToList();
        return access.IsAdmin || ids.Count > 0 ? ids : null;
    }

    private async Task<AppUser?> FindUnregisteredAsync(int id, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (GetScope(access) is not { } scope)
        {
            return null;
        }

        return await db.Users.FirstOrDefaultAsync(
            u => u.Id == id && !u.IsRegistered && !u.IsSuspended && (access.IsAdmin || u.Memberships.Any(m => scope.Contains(m.GroupId))), ct);
    }
}

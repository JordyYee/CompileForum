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

/// <summary>成員清單與成員資料。組長只能看自己的組別；修改、停權與角色只有系統管理員可以操作。</summary>
public sealed class MembersController(
    AppDbContext db,
    MemberQueries queries,
    MemberAdminService members,
    AuditService audit,
    IAccessService accessService) : ForumController(accessService)
{
    [HttpGet]
    public async Task<IActionResult> Index(int? groupId, string? q, bool suspended = false, int page = 1, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(ct);
        var groups = access.MemberGroups.ToList();
        var group = groupId is null ? groups.FirstOrDefault() : groups.FirstOrDefault(g => g.Id == groupId);
        if (group is null || (suspended && !access.IsAdmin))
        {
            return NotFound();
        }

        q = Limit(q, MaxSearchLength);
        var rows = await queries.ListAsync(group, suspended, q, page, ct);
        // 搜尋的文字可能是姓名，不寫進紀錄
        await audit.WriteAsync(
            string.IsNullOrEmpty(q) ? AuditActions.MemberListViewed : AuditActions.MemberSearched,
            nameof(Group), group.Id, $"{(suspended ? "已停權，" : string.Empty)}第 {rows.Page} 頁，符合 {rows.TotalCount} 人");
        return View(new MemberListPage(groups, group, rows, q, suspended, access.IsAdmin, access.CanManageMembers(group)));
    }

    /// <summary>完整的個人資料。每次查看都留下稽核紀錄。</summary>
    [HttpGet, RequireRecentPassword]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (await queries.FindVisibleAsync(access, id, ct) is not { } user)
        {
            return NotFound();
        }

        await audit.WriteAsync(AuditActions.MemberViewed, nameof(AppUser), id);
        var visible = access.Groups.Select(g => g.Id).ToHashSet();
        var groups = user.Memberships.Where(m => visible.Contains(m.GroupId)).Select(m => m.Group!.Name).Order(GroupNameComparer.Instance).ToList();
        return View(new MemberDetailsPage(user, groups, access.IsAdmin, id == access.UserId));
    }

    [HttpGet, Authorize(Policy = Policies.SystemAdmin), RequireRecentPassword]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        if (await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct) is not { } user)
        {
            return NotFound();
        }

        await audit.WriteAsync(AuditActions.MemberViewed, nameof(AppUser), id, "開啟編輯頁");
        return View(MemberEditInput.From(user));
    }

    [HttpPost, Authorize(Policy = Policies.SystemAdmin), RequireRecentPassword]
    public async Task<IActionResult> Edit(MemberEditInput input, CancellationToken ct)
    {
        if (await db.Users.FirstOrDefaultAsync(u => u.Id == input.Id, ct) is not { } user)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return View(input);
        }

        await members.UpdateProfileAsync(user, input.ToProfile(), input.Name);
        this.FlashSuccess("成員資料已儲存。");
        return RedirectToAction(nameof(Details), new { id = user.Id });
    }

    [HttpPost, Authorize(Policy = Policies.SystemAdmin), RequireRecentPassword]
    public async Task<IActionResult> Suspend(int id, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        this.Flash(await members.SuspendAsync(id, access.UserId, ct), "成員已停權，並移出所有組別。");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Authorize(Policy = Policies.SystemAdmin), RequireRecentPassword]
    public async Task<IActionResult> Resume(int id, CancellationToken ct)
    {
        this.Flash(await members.ResumeAsync(id, ct), "成員已復權。請到「成員調整」把這位成員加入組別。");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Authorize(Policy = Policies.SystemAdmin), RequireRecentPassword]
    public async Task<IActionResult> ChangeRole(int id, SystemRole role, CancellationToken ct)
    {
        if (!Enum.IsDefined(role))
        {
            return BadRequest();
        }

        var access = await GetAccessAsync(ct);
        this.Flash(await members.ChangeRoleAsync(id, role, access.UserId, ct), $"角色已改為「{MemberOptions.RoleName(role)}」。");
        return RedirectToAction(nameof(Details), new { id });
    }
}

using CompileForum.Web.Data;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Members;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Controllers;

/// <summary>組別管理。組長與權限設定屬於權限變更，需再次確認密碼。</summary>
[Authorize(Policy = Policies.SystemAdmin), RequireRecentPassword]
public sealed class GroupAdminController(AppDbContext db, GroupAdminService groups) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await groups.ListAsync(ct));

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) =>
        View("Edit", await ToPageAsync(new GroupInput { LeaderCanManageMembers = true }, canArchive: false, ct));

    [HttpPost]
    public async Task<IActionResult> Create([Bind(Prefix = "Input")] GroupInput input, CancellationToken ct)
    {
        input.IsArchived = false;
        if (ModelState.IsValid)
        {
            var result = await groups.CreateAsync(input.ToSettings(), ct);
            if (result.Succeeded)
            {
                this.FlashSuccess($"已新增組別「{input.Name.Trim()}」。");
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddModelError(string.Empty, result.Error!);
        }

        return View("Edit", await ToPageAsync(input, canArchive: false, ct));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        if (await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct) is not { } group)
        {
            return NotFound();
        }

        var input = new GroupInput
        {
            Id = group.Id,
            Name = group.Name,
            LeaderId = group.LeaderId,
            DeputyLeaderId = group.DeputyLeaderId,
            LeaderCanManageMembers = group.LeaderCanManageMembers,
            LeaderCanModerate = group.LeaderCanModerate,
            IsArchived = group.IsArchived,
        };
        return View(await ToPageAsync(input, group.ParentGroupId is not null, ct));
    }

    [HttpPost]
    public async Task<IActionResult> Edit([Bind(Prefix = "Input")] GroupInput input, CancellationToken ct)
    {
        if (await db.Groups.FirstOrDefaultAsync(g => g.Id == input.Id, ct) is not { } group)
        {
            return NotFound();
        }

        var canArchive = group.ParentGroupId is not null;
        if (!canArchive)
        {
            input.IsArchived = group.IsArchived;
        }

        if (ModelState.IsValid)
        {
            var result = await groups.UpdateAsync(group, input.ToSettings(), ct);
            if (result.Succeeded)
            {
                this.FlashSuccess($"組別「{group.Name}」已儲存。");
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddModelError(string.Empty, result.Error!);
        }

        return View(await ToPageAsync(input, canArchive, ct));
    }

    private async Task<GroupEditPage> ToPageAsync(GroupInput input, bool canArchive, CancellationToken ct)
    {
        // 同名的人以會員編號區分
        var people = await db.Users.AsNoTracking()
            .Where(u => !u.IsSuspended)
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new { u.Id, u.DisplayName, u.MemberNo })
            .ToListAsync(ct);
        return new GroupEditPage(
            input,
            people.Select(u => new PersonOption(u.Id, string.IsNullOrEmpty(u.MemberNo) ? u.DisplayName : $"{u.DisplayName}（{u.MemberNo}）")).ToList(),
            canArchive);
    }
}

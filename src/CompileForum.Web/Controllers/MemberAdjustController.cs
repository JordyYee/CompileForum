using System.ComponentModel.DataAnnotations;
using CompileForum.Web.Data.Configurations;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Members;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace CompileForum.Web.Controllers;

/// <summary>組別成員的加入與移除。只有系統管理員，以及組別設定允許增減成員的組長可以使用。</summary>
public sealed class MemberAdjustController(
    MemberQueries queries,
    MembershipService membership,
    IAccessService accessService) : ForumController(accessService)
{
    [HttpGet]
    public async Task<IActionResult> Index(int? groupId, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var group = groupId is null ? access.ManageableGroups.FirstOrDefault() : FindManageable(access, groupId.Value);
        return group is null ? NotFound() : View(await ToPageAsync(access, group, new AddMemberInput { GroupId = group.Id }, [], ct));
    }

    /// <summary>加入新成員。有同名的人時先列出來確認，避免重複建立帳號。</summary>
    [HttpPost]
    public async Task<IActionResult> Add([Bind(Prefix = "Input")] AddMemberInput input, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (FindManageable(access, input.GroupId) is not { } group)
        {
            return NotFound();
        }

        IReadOnlyList<SameNameMember> sameName = [];
        if (ModelState.IsValid)
        {
            sameName = input.ConfirmedNew ? [] : await membership.FindSameNameAsync(input.Name, group.Id, ct);
            if (sameName.Count == 0)
            {
                await membership.CreateAsync(group, new NewMember(input.Name, input.Honorific, input.Email), access.Name, ct);
                this.FlashSuccess($"已加入「{input.Name.Trim()}」，邀請信會在幾分鐘內寄出。");
                return RedirectToAction(nameof(Index), new { groupId = group.Id });
            }
        }

        return View(nameof(Index), await ToPageAsync(access, group, input, sameName, ct));
    }

    [HttpPost]
    public async Task<IActionResult> AddExisting(int groupId, int userId, [Required, StringLength(FieldLengths.DisplayName)] string name, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (!ModelState.IsValid || FindManageable(access, groupId) is not { } group)
        {
            return NotFound();
        }

        this.Flash(await membership.AddExistingAsync(group, userId, name, access.Name, ct), $"已把「{name}」加入組別，並寄出通知信。");
        return RedirectToAction(nameof(Index), new { groupId });
    }

    [HttpPost]
    public async Task<IActionResult> Remove(int groupId, int userId, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (FindManageable(access, groupId) is not { } group)
        {
            return NotFound();
        }

        this.Flash(await membership.RemoveAsync(group, userId, ct), "已把成員移出組別。");
        return RedirectToAction(nameof(Index), new { groupId });
    }

    private static GroupAccess? FindManageable(UserAccess access, int groupId) =>
        access.ManageableGroups.FirstOrDefault(g => g.Id == groupId);

    private async Task<MemberAdjustPage> ToPageAsync(UserAccess access, GroupAccess group, AddMemberInput input, IReadOnlyList<SameNameMember> sameName, CancellationToken ct) =>
        new(access.ManageableGroups.ToList(), group, await queries.ListAllAsync(group, ct), input, sameName);
}

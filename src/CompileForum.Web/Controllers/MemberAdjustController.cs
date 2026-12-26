using System.ComponentModel.DataAnnotations;
using CompileForum.Web.Data.Configurations;
using CompileForum.Web.Data.Entities;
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
    AuditService audit,
    IAccessService accessService) : ForumController(accessService)
{
    [HttpGet]
    public async Task<IActionResult> Index(int? groupId, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var group = groupId is null ? access.ManageableGroups.FirstOrDefault() : FindManageable(access, groupId.Value);
        return group is null ? NotFound() : View(await ToPageAsync(access, group, new AddMemberInput { GroupId = group.Id }, null, ct));
    }

    /// <summary>加入成員的第一步：找人。使用 POST，姓名與會員編號才不會留在網址和主機紀錄中。</summary>
    [HttpPost]
    public async Task<IActionResult> Find([Bind(Prefix = "Find")] FindMemberInput input, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (FindManageable(access, input.GroupId) is not { } group)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            this.FlashError($"請輸入姓名、登入帳號或會員編號，最多 {FieldLengths.DisplayName} 個字。");
            return RedirectToAction(nameof(Index), new { groupId = group.Id });
        }

        var keyword = input.Keyword.Trim();
        var matches = await membership.FindMatchesAsync(keyword, group.Id, ct);
        // 用登入帳號或會員編號找到人時，不把它帶進新成員的「姓名」欄
        var newName = matches.Count == 0 || matches.Any(m => m.SameName) ? keyword : string.Empty;
        return View(nameof(Index), await ToPageAsync(access, group, new AddMemberInput { GroupId = group.Id, Name = newName }, new MemberSearch(keyword, matches), ct));
    }

    /// <summary>建立新成員。已經有相符的人時先列出來確認，避免重複建立帳號。</summary>
    [HttpPost]
    public async Task<IActionResult> Add([Bind(Prefix = "Input")] AddMemberInput input, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (FindManageable(access, input.GroupId) is not { } group)
        {
            return NotFound();
        }

        var name = input.Name?.Trim() ?? string.Empty;
        var matches = name.Length == 0 ? [] : await membership.FindMatchesAsync(name, group.Id, ct);
        if (ModelState.IsValid && (matches.Count == 0 || input.ConfirmedFor?.Trim() == name))
        {
            await membership.CreateAsync(group, new NewMember(name, input.Honorific, input.Email), access.Name, ct);
            this.FlashSuccess($"已建立新成員「{name}」並加入「{group.Name}」，邀請信會在幾分鐘內寄出。");
            return RedirectToAction(nameof(Index), new { groupId = group.Id });
        }

        return View(nameof(Index), await ToPageAsync(access, group, input, new MemberSearch(name, matches), ct));
    }

    [HttpPost]
    public async Task<IActionResult> AddExisting(int groupId, int userId, [Required, StringLength(FieldLengths.DisplayName)] string keyword, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (!ModelState.IsValid || FindManageable(access, groupId) is not { } group)
        {
            return NotFound();
        }

        var result = await membership.AddExistingAsync(group, userId, keyword, access.Name, ct);
        this.Flash(result, result.Succeeded ? $"已把「{result.Value}」加入「{group.Name}」，並寄出通知信。" : string.Empty);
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

    /// <summary>頁面會列出成員，每次顯示都留下稽核紀錄。搜尋的文字可能是姓名，不寫進紀錄。</summary>
    private async Task<MemberAdjustPage> ToPageAsync(UserAccess access, GroupAccess group, AddMemberInput input, MemberSearch? search, CancellationToken ct)
    {
        var members = await queries.ListAllAsync(group, ct);
        await audit.WriteAsync(
            search is null ? AuditActions.MemberListViewed : AuditActions.MemberSearched,
            nameof(Group), group.Id, search is null ? $"調整成員，{members.Count} 人" : $"調整成員，符合 {search.Matches.Count} 人");
        return new MemberAdjustPage(access.ManageableGroups.ToList(), group, members, input, search);
    }
}

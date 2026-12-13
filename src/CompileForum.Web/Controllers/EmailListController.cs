using CompileForum.Web.Data.Entities;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Members;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace CompileForum.Web.Controllers;

/// <summary>整組的信箱清單，供組長複製後寄信。屬於個資匯出，需再次確認密碼並留下稽核紀錄（SEC-AUTH-06、SEC-LOG-05）。</summary>
[RequireRecentPassword]
public sealed class EmailListController(MemberQueries queries, AuditService audit, IAccessService accessService) : ForumController(accessService)
{
    [HttpGet]
    public async Task<IActionResult> Index(int? groupId, CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        var groups = access.MemberGroups.ToList();
        var group = groupId is null ? groups.FirstOrDefault() : groups.FirstOrDefault(g => g.Id == groupId);
        if (group is null)
        {
            return NotFound();
        }

        var emails = await queries.ListEmailsAsync(group, ct);
        await audit.WriteAsync(AuditActions.EmailListExported, nameof(Group), group.Id, $"{emails.Count} 筆");
        return View(new EmailListPage(groups, group, emails));
    }
}

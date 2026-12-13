using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Models;
using CompileForum.Web.Services.Members;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Controllers;

/// <summary>個人資料與修改密碼。只處理目前登入的人，不接受其他成員編號。</summary>
public sealed class ProfileController(
    AppDbContext db,
    MemberAdminService members,
    AccountService accounts,
    IAccessService accessService) : ForumController(accessService)
{
    [HttpGet, RequireRecentPassword]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var user = await GetCurrentUserAsync(ct);
        return View(await ToPageAsync(user, ProfileInput.From(user), ct));
    }

    [HttpPost, RequireRecentPassword]
    public async Task<IActionResult> Index([Bind(Prefix = "Input")] ProfileInput input, CancellationToken ct)
    {
        var user = await GetCurrentUserAsync(ct);
        if (!ModelState.IsValid)
        {
            return View(await ToPageAsync(user, input, ct));
        }

        await members.UpdateProfileAsync(user, input.ToProfile(), newName: null);
        await accounts.RefreshSignInAsync(user);
        this.FlashSuccess("個人資料已儲存。");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult ChangePassword() => View(new ChangePasswordInput());

    [HttpPost, EnableRateLimiting(RateLimits.Login)]
    public async Task<IActionResult> ChangePassword(ChangePasswordInput input, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var result = await accounts.ChangePasswordAsync(await GetCurrentUserAsync(ct), input.CurrentPassword, input.Password);
            if (result.Succeeded)
            {
                this.FlashSuccess("密碼已更新，其他裝置上的登入會自動登出。");
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddModelError(string.Empty, result.Error!);
        }

        return View(input);
    }

    private async Task<AppUser> GetCurrentUserAsync(CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        return await db.Users.SingleAsync(u => u.Id == access.UserId, ct);
    }

    private async Task<ProfilePage> ToPageAsync(AppUser user, ProfileInput input, CancellationToken ct)
    {
        var groups = await db.GroupMembers.AsNoTracking().Where(m => m.UserId == user.Id).Select(m => m.Group!.Name).ToListAsync(ct);
        return new ProfilePage(input, user.DisplayName, user.UserName, groups.Order(GroupNameComparer.Instance).ToList());
    }
}

using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Mail;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Security;

/// <summary>登入、忘記密碼、設定密碼。密碼雜湊與鎖定都使用 ASP.NET Core Identity（SEC-AUTH-01、02）。</summary>
public sealed class AccountService(
    AppDbContext db,
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    RecentPasswordService recentPassword,
    MemberMailer mailer,
    AuditService audit,
    TimeProvider clock,
    IHttpContextAccessor http)
{
    private static readonly AppUser DummyUser = new() { DisplayName = string.Empty };
    private static readonly Lazy<string> DummyHash = new(() => new PasswordHasher<AppUser>().HashPassword(DummyUser, Guid.NewGuid().ToString()));

    /// <summary>成功回傳 true。失敗原因只寫入稽核紀錄，不回傳給畫面（SEC-AUTH-04）。</summary>
    public async Task<bool> SignInAsync(string userName, string password)
    {
        var user = await users.FindByNameAsync(userName.Trim());
        if (user is null || user.IsSuspended || !user.IsRegistered || user.PasswordHash is null)
        {
            // 花費與正常驗證相同的時間，無法從回應快慢判斷帳號是否存在
            users.PasswordHasher.VerifyHashedPassword(DummyUser, DummyHash.Value, password);
            await audit.WriteAsync(AuditActions.LoginFailed, nameof(AppUser), user?.Id, user is null ? "帳號不存在" : "帳號未啟用或已停權", succeeded: false);
            return false;
        }

        var result = await signIn.PasswordSignInAsync(user, password, isPersistent: false, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            await audit.WriteAsync(
                result.IsLockedOut ? AuditActions.LoginLockedOut : AuditActions.LoginFailed,
                nameof(AppUser), user.Id, succeeded: false);
            return false;
        }

        var now = clock.GetLocalNow().DateTime;
        user.LastLoginAt = now;
        db.LoginLogs.Add(new LoginLog { UserId = user.Id, LoginAt = now, IpAddress = http.HttpContext?.Connection.RemoteIpAddress?.ToString() });
        audit.Add(AuditActions.LoginSucceeded, nameof(AppUser), user.Id, actorId: user.Id);
        await db.SaveChangesAsync();
        recentPassword.MarkConfirmed(user.Id, user.SecurityStamp!);
        return true;
    }

    /// <param name="idle">是否因為太久沒有操作，由網頁自動登出</param>
    public async Task SignOutAsync(bool idle)
    {
        await signIn.SignOutAsync();
        recentPassword.Clear();
        await audit.WriteAsync(AuditActions.Logout, detail: idle ? "閒置自動登出" : null);
    }

    /// <summary>敏感操作前再次確認密碼，錯誤次數同樣計入鎖定</summary>
    public async Task<bool> ConfirmPasswordAsync(AppUser user, string password)
    {
        var result = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            await audit.WriteAsync(AuditActions.LoginFailed, nameof(AppUser), user.Id, "敏感操作前的密碼確認", succeeded: false);
            return false;
        }

        recentPassword.MarkConfirmed(user.Id, user.SecurityStamp!);
        return true;
    }

    /// <summary>
    /// 寄出重設密碼信。有填帳號就以帳號為準（有成員共用信箱），沒填則比對姓名與 Email。
    /// 找不到時不回報，畫面顯示的訊息相同。
    /// </summary>
    public async Task RequestPasswordResetAsync(string? userName, string? name, string? email, CancellationToken ct)
    {
        var query = db.Users.Where(u => u.IsRegistered && !u.IsSuspended && u.UserName != null);
        if (!string.IsNullOrWhiteSpace(userName))
        {
            var normalized = users.NormalizeName(userName.Trim());
            query = query.Where(u => u.NormalizedUserName == normalized);
        }
        else
        {
            var normalizedEmail = users.NormalizeEmail(email?.Trim() ?? string.Empty);
            var trimmedName = name?.Trim() ?? string.Empty;
            query = query.Where(u => u.DisplayName == trimmedName && u.NormalizedEmail == normalizedEmail);
        }

        var found = await query.Take(5).ToListAsync(ct);
        foreach (var user in found)
        {
            await mailer.SendPasswordResetAsync(user);
        }

        await audit.WriteAsync(AuditActions.PasswordResetRequested, nameof(AppUser), found.FirstOrDefault()?.Id, $"符合 {found.Count} 個帳號", succeeded: found.Count > 0);
    }

    /// <summary>確認郵件連結有效，回傳對應的成員；無效時回傳 null</summary>
    public async Task<AppUser?> FindByLinkAsync(int userId, bool isInvitation, string? encodedToken)
    {
        var token = DecodeToken(encodedToken);
        var user = token is null ? null : await db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsSuspended);
        if (user is null)
        {
            return null;
        }

        var valid = isInvitation
            ? await users.VerifyUserTokenAsync(user, InviteTokenProvider.ProviderName, InviteTokenProvider.Purpose, token!)
            : user.IsRegistered && await users.VerifyUserTokenAsync(user, users.Options.Tokens.PasswordResetTokenProvider, UserManager<AppUser>.ResetPasswordTokenPurpose, token!);
        return valid ? user : null;
    }

    /// <summary>透過郵件連結設定密碼。還沒報到的成員同時設定登入帳號並完成報到。</summary>
    public async Task<OperationResult> SetPasswordAsync(AppUser user, string? userName, string password)
    {
        if (!user.IsRegistered)
        {
            var name = userName?.Trim() ?? string.Empty;
            if (name.Length == 0)
            {
                return OperationResult.Failure("請設定登入帳號。");
            }

            if (await users.FindByNameAsync(name) is not null)
            {
                return OperationResult.Failure("這個帳號已經有人使用，請換一個。");
            }

            user.UserName = name;
            user.IsRegistered = true;
        }

        foreach (var validator in users.PasswordValidators)
        {
            var validation = await validator.ValidateAsync(users, user, password);
            if (!validation.Succeeded)
            {
                return OperationResult.Failure(Describe(validation));
            }
        }

        // 更換 SecurityStamp 後，這封信的連結和其他裝置的登入都會失效
        user.PasswordHash = users.PasswordHasher.HashPassword(user, password);
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        audit.Add(AuditActions.PasswordChanged, nameof(AppUser), user.Id, "透過郵件連結", actorId: user.Id);
        var result = await users.UpdateSecurityStampAsync(user);
        return result.Succeeded ? OperationResult.Success() : OperationResult.Failure(Describe(result));
    }

    public async Task<OperationResult> ChangePasswordAsync(AppUser user, string currentPassword, string newPassword)
    {
        if (!await ConfirmPasswordAsync(user, currentPassword))
        {
            return OperationResult.Failure("目前的密碼不正確。");
        }

        var result = await users.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!result.Succeeded)
        {
            return OperationResult.Failure(Describe(result));
        }

        await audit.WriteAsync(AuditActions.PasswordChanged, nameof(AppUser), user.Id, "本人修改");
        await RefreshSignInAsync(user);
        return OperationResult.Success();
    }

    /// <summary>SecurityStamp 改變後，保留目前裝置的登入，其他裝置則會登出</summary>
    public async Task RefreshSignInAsync(AppUser user)
    {
        await signIn.RefreshSignInAsync(user);
        recentPassword.MarkConfirmed(user.Id, user.SecurityStamp!);
    }

    private static string? DecodeToken(string? encoded)
    {
        try
        {
            return string.IsNullOrEmpty(encoded) ? null : System.Text.Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(encoded));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string Describe(IdentityResult result) => string.Join(" ", result.Errors.Select(e => e.Code switch
    {
        nameof(IdentityErrorDescriber.PasswordTooShort) or nameof(PasswordRuleValidator) => PasswordRules.ErrorText,
        nameof(IdentityErrorDescriber.DuplicateUserName) => "這個帳號已經有人使用，請換一個。",
        nameof(IdentityErrorDescriber.InvalidUserName) => "帳號格式不正確。",
        _ => "無法儲存，請再試一次。",
    }).Distinct());
}

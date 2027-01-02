using System.ComponentModel.DataAnnotations;
using System.Text;
using CompileForum.Web.Data.Entities;
using Microsoft.AspNetCore.Identity;

namespace CompileForum.Web.Infrastructure;

/// <summary>
/// 密碼規則：至少 8 個字，要有中文或英文，而且要有符號。設定新密碼時必須符合；舊密碼不符合時只在登入後提醒。
/// 見 SECURITY_BOUNDARY.md 的 EX-2026-003。修改規則時，password.js 的即時檢查也要一起改。
/// </summary>
public static class PasswordRules
{
    public const int MinLength = 8;
    public const int MaxLength = 128;
    public const string ErrorText = "密碼至少要 8 個字，要有中文或英文，而且要有符號（例如 ! @ # -）。";

    /// <summary>只逐字看過一次，不查資料庫。與 password.js 相同，全形符號也算符號，空白不算。</summary>
    public static bool IsStrong(string password)
    {
        var hasLetter = false;
        var hasSymbol = false;
        foreach (var rune in password.EnumerateRunes())
        {
            hasLetter |= Rune.IsLetter(rune);
            hasSymbol |= Rune.IsPunctuation(rune) || Rune.IsSymbol(rune);
        }

        return password.Length >= MinLength && hasLetter && hasSymbol;
    }
}

/// <summary>連續輸入錯誤的密碼時，暫停登入。時間到會自動恢復，用「忘記密碼」重設也會立即恢復。</summary>
public static class LockoutRules
{
    public const int MaxFailures = 3;
    public const int Minutes = 30;
}

/// <summary>檢查表單中的新密碼，錯誤顯示在欄位下方</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class StrongPasswordAttribute() : ValidationAttribute(PasswordRules.ErrorText)
{
    /// <summary>沒有填寫時由 Required 提示</summary>
    public override bool IsValid(object? value) => value is not string { Length: > 0 } password || PasswordRules.IsStrong(password);
}

/// <summary>登入元件儲存新密碼前的檢查，不論從哪個頁面設定都會執行</summary>
public sealed class PasswordRuleValidator : IPasswordValidator<AppUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user, string? password) =>
        Task.FromResult(PasswordRules.IsStrong(password ?? string.Empty)
            ? IdentityResult.Success
            : IdentityResult.Failed(new IdentityError { Code = nameof(PasswordRuleValidator), Description = PasswordRules.ErrorText }));
}

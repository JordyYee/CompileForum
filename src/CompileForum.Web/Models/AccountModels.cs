using System.ComponentModel.DataAnnotations;
using CompileForum.Web.Data.Configurations;
using CompileForum.Web.Infrastructure;

namespace CompileForum.Web.Models;

public sealed class LoginInput
{
    [Display(Name = "帳號"), Required(ErrorMessage = "請輸入帳號。"), StringLength(FieldLengths.UserName, ErrorMessage = "帳號過長。")]
    public string UserName { get; set; } = string.Empty;

    [Display(Name = "密碼"), Required(ErrorMessage = "請輸入密碼。"), StringLength(PasswordRules.MaxLength, ErrorMessage = "密碼過長。"), DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [StringLength(2000)]
    public string? ReturnUrl { get; set; }
}

public sealed class ForgotPasswordInput : IValidatableObject
{
    [Display(Name = "登入帳號"), StringLength(FieldLengths.UserName, ErrorMessage = "帳號過長。")]
    public string? UserName { get; set; }

    [Display(Name = "姓名"), StringLength(FieldLengths.DisplayName, ErrorMessage = "姓名過長。")]
    public string? Name { get; set; }

    [Display(Name = "Email"), StringLength(FieldLengths.Email, ErrorMessage = "Email 過長。"), EmailAddress(ErrorMessage = "Email 格式不正確。")]
    public string? Email { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(UserName) && (string.IsNullOrWhiteSpace(Name) || string.IsNullOrWhiteSpace(Email)))
        {
            yield return new ValidationResult("請填寫登入帳號；忘記帳號時，請填寫姓名和 Email。");
        }
    }
}

/// <summary>設定新密碼共用的兩個欄位</summary>
public abstract class NewPasswordInput
{
    [Display(Name = "新密碼"), Required(ErrorMessage = "請輸入新密碼。"), DataType(DataType.Password)]
    [StringLength(PasswordRules.MaxLength, MinimumLength = PasswordRules.MinLength, ErrorMessage = "密碼長度需為 {2} 到 {1} 個字。")]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "再輸入一次新密碼"), Required(ErrorMessage = "請再輸入一次新密碼。"), DataType(DataType.Password)]
    [StringLength(PasswordRules.MaxLength), Compare(nameof(Password), ErrorMessage = "兩次輸入的密碼不同。")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public sealed class SetPasswordInput : NewPasswordInput
{
    public int Id { get; set; }

    public bool Invite { get; set; }

    [Required, StringLength(2000)]
    public string Token { get; set; } = string.Empty;

    [Display(Name = "登入帳號"), StringLength(FieldLengths.UserName, ErrorMessage = "帳號最多 {1} 個字。")]
    public string? UserName { get; set; }
}

/// <param name="ExistingUserName">已有帳號的成員顯示原帳號；null 表示要由本人設定</param>
public sealed record SetPasswordPage(SetPasswordInput Input, string MemberName, string? ExistingUserName);

public sealed class ChangePasswordInput : NewPasswordInput
{
    [Display(Name = "目前的密碼"), Required(ErrorMessage = "請輸入目前的密碼。"), StringLength(PasswordRules.MaxLength), DataType(DataType.Password)]
    public string CurrentPassword { get; set; } = string.Empty;
}

public sealed class ConfirmPasswordInput
{
    [Display(Name = "密碼"), Required(ErrorMessage = "請輸入密碼。"), StringLength(PasswordRules.MaxLength), DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [StringLength(2000)]
    public string? ReturnUrl { get; set; }
}

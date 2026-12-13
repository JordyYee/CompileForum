using CompileForum.Web.Data.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CompileForum.Web.Services.Security;

public sealed class InviteTokenProviderOptions : DataProtectionTokenProviderOptions;

/// <summary>邀請報到與上線通知使用的權杖，有效期比「忘記密碼」長。綁定 SecurityStamp，設定密碼後即失效。</summary>
public sealed class InviteTokenProvider(
    IDataProtectionProvider dataProtection,
    IOptions<InviteTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<AppUser>> logger)
    : DataProtectorTokenProvider<AppUser>(dataProtection, options, logger)
{
    public const string ProviderName = "Invite";
    public const string Purpose = "SetFirstPassword";
    public const int ValidDays = 7;
}

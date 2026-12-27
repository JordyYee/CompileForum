using Microsoft.AspNetCore.Authorization;

namespace CompileForum.Web.Services.Security;

/// <summary>已登入而且沒有停權。這是所有頁面的預設要求。</summary>
public sealed class ActiveMemberRequirement : IAuthorizationRequirement;

/// <summary>系統管理員</summary>
public sealed class SystemAdminRequirement : IAuthorizationRequirement;

/// <summary>可以還原與永久刪除「已刪除項目」：系統管理員與總覽管理員</summary>
public sealed class RestoreRequirement : IAuthorizationRequirement;

/// <summary>權限每次都從資料庫讀取，不放在登入 Cookie 裡，調整後立即生效</summary>
public sealed class AccessRequirementHandler(IAccessService accessService) : IAuthorizationHandler
{
    public async Task HandleAsync(AuthorizationHandlerContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true || await accessService.GetAsync() is not { } access)
        {
            return;
        }

        foreach (var requirement in context.PendingRequirements.ToList())
        {
            if (requirement is ActiveMemberRequirement
                || (requirement is SystemAdminRequirement && access.IsAdmin)
                || (requirement is RestoreRequirement && access.CanRestore))
            {
                context.Succeed(requirement);
            }
        }
    }
}

public static class Policies
{
    public const string SystemAdmin = "SystemAdmin";

    public const string Restore = "Restore";

    public static IServiceCollection AddForumAuthorization(this IServiceCollection services)
    {
        services.AddScoped<IAuthorizationHandler, AccessRequirementHandler>();
        var activeMember = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new ActiveMemberRequirement()).Build();
        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(activeMember)
            .SetFallbackPolicy(activeMember) // SEC-AZ-01：沒有標註的端點一律需要登入
            .AddPolicy(SystemAdmin, p => p.Combine(activeMember).AddRequirements(new SystemAdminRequirement()))
            .AddPolicy(Restore, p => p.Combine(activeMember).AddRequirements(new RestoreRequirement()));
        return services;
    }
}

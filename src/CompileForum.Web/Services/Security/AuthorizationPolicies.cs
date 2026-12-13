using Microsoft.AspNetCore.Authorization;

namespace CompileForum.Web.Services.Security;

/// <summary>已登入而且沒有停權。這是所有頁面的預設要求。</summary>
public sealed class ActiveMemberRequirement : IAuthorizationRequirement;

/// <summary>系統管理員</summary>
public sealed class SystemAdminRequirement : IAuthorizationRequirement;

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
            if (requirement is ActiveMemberRequirement || (requirement is SystemAdminRequirement && access.IsAdmin))
            {
                context.Succeed(requirement);
            }
        }
    }
}

public static class Policies
{
    public const string SystemAdmin = "SystemAdmin";

    public static IServiceCollection AddForumAuthorization(this IServiceCollection services)
    {
        services.AddScoped<IAuthorizationHandler, AccessRequirementHandler>();
        var activeMember = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new ActiveMemberRequirement()).Build();
        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(activeMember)
            .SetFallbackPolicy(activeMember) // SEC-AZ-01：沒有標註的端點一律需要登入
            .AddPolicy(SystemAdmin, p => p.Combine(activeMember).AddRequirements(new SystemAdminRequirement()));
        return services;
    }
}

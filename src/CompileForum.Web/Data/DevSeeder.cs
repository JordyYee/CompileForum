using CompileForum.Web.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Data;

/// <summary>
/// 只在開發環境執行：建立五個不同角色的測試帳號。
/// 密碼來自 user-secrets 或環境變數的 DevSeed:Password，不寫在程式或設定檔中（SEC-SEC-01）。
/// </summary>
public static class DevSeeder
{
    private const string GroupName = "開發測試組";

    public static async Task RunAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DevSeeder));
        var password = scope.ServiceProvider.GetRequiredService<IConfiguration>()["DevSeed:Password"];
        if (string.IsNullOrEmpty(password))
        {
            logger.LogInformation("沒有設定 DevSeed:Password，不建立開發測試帳號。設定方式見 README。");
            return;
        }

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        if (!await db.Database.CanConnectAsync() || (await db.Database.GetPendingMigrationsAsync()).Any())
        {
            logger.LogWarning("開發資料庫尚未建立或不是最新版本，請先執行 dotnet ef database update。");
            return;
        }

        await EnsureUserAsync(users, "dev-admin", "測試管理員", SystemRole.Admin, password);
        await EnsureUserAsync(users, "dev-overview", "測試總覽", SystemRole.Overview, password);
        var leader = await EnsureUserAsync(users, "dev-leader", "測試組長", SystemRole.Member, password);
        var member = await EnsureUserAsync(users, "dev-member", "測試組員", SystemRole.Member, password);
        await EnsureUserAsync(users, "dev-outsider", "測試非組員", SystemRole.Member, password);
        await EnsureGroupAsync(db, leader, member);
    }

    private static async Task<AppUser> EnsureUserAsync(UserManager<AppUser> users, string userName, string displayName, SystemRole role, string password)
    {
        if (await users.FindByNameAsync(userName) is { } existing)
        {
            if (!await users.CheckPasswordAsync(existing, password))
            {
                existing.PasswordHash = users.PasswordHasher.HashPassword(existing, password);
                await users.UpdateSecurityStampAsync(existing);
            }

            return existing;
        }

        var user = new AppUser
        {
            UserName = userName,
            DisplayName = displayName,
            Email = userName + "@example.com",
            Role = role,
            IsRegistered = true,
            CreatedAt = DateTime.Now,
        };
        // 直接產生雜湊值，不檢查密碼規則：可以用簡單的密碼測試登入後的提醒
        user.PasswordHash = users.PasswordHasher.HashPassword(user, password);
        var result = await users.CreateAsync(user);
        return result.Succeeded
            ? user
            : throw new InvalidOperationException("無法建立開發帳號：" + string.Join("、", result.Errors.Select(e => e.Code)));
    }

    private static async Task EnsureGroupAsync(AppDbContext db, AppUser leader, AppUser member)
    {
        if (await db.Groups.AnyAsync(g => g.Name == GroupName))
        {
            return;
        }

        var root = await db.Groups.FirstOrDefaultAsync(g => g.ParentGroupId == null && !g.IsArchived);
        if (root is null)
        {
            root = new Group { Name = "編譯組" };
            db.Groups.Add(root);
            await db.SaveChangesAsync();
        }

        var group = new Group { Name = GroupName, ParentGroupId = root.Id, LeaderId = leader.Id, LeaderCanManageMembers = true, LeaderCanModerate = true };
        group.Members.Add(new GroupMember { UserId = leader.Id });
        group.Members.Add(new GroupMember { UserId = member.Id });
        db.Groups.Add(group);
        await db.SaveChangesAsync();
    }
}

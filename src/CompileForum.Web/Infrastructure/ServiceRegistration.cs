using CompileForum.Web.Data;
using CompileForum.Web.Services.Discussions;
using CompileForum.Web.Services.Files;
using CompileForum.Web.Services.Mail;
using CompileForum.Web.Services.Members;
using CompileForum.Web.Services.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CompileForum.Web.Infrastructure;

public static class ServiceRegistration
{
    public static IServiceCollection AddForumOptions(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddOptions<SiteOptions>().Bind(configuration.GetSection(SiteOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<FileStorageOptions>().Bind(configuration.GetSection(FileStorageOptions.Section)).ValidateDataAnnotations()
            .Validate(o => !IsInWebRoot(environment, o.StoragePath) && !IsInWebRoot(environment, o.LegacyUploadPath), "檔案資料夾不可以放在 wwwroot 之下（SEC-FILE-04）。")
            .Validate(o => o.MaxTotalSizeMb >= o.MaxFileSizeMb, "FileStorage:MaxTotalSizeMb 不可以小於 MaxFileSizeMb。")
            .ValidateOnStart();
        services.AddOptions<SmtpOptions>().Bind(configuration.GetSection(SmtpOptions.Section)).ValidateDataAnnotations()
            .Validate(o => environment.IsDevelopment() || (o.Host.Length > 0 && o.FromAddress.Length > 0), "正式環境必須設定 Smtp:Host 與 Smtp:FromAddress。")
            .ValidateOnStart();

        // 相對路徑以網站根目錄為準
        services.PostConfigure<FileStorageOptions>(o =>
        {
            o.StoragePath = ToAbsolute(environment, o.StoragePath);
            o.LegacyUploadPath = ToAbsolute(environment, o.LegacyUploadPath);
        });
        return services;
    }

    public static IServiceCollection AddForumServices(this IServiceCollection services)
    {
        services.AddDbContext<AppDbContext>((sp, o) => o.UseSqlServer(
            sp.GetRequiredService<IConfiguration>().GetConnectionString("Default") is { Length: > 0 } connection
                ? connection
                : throw new InvalidOperationException("尚未設定 ConnectionStrings:Default。")));
        services.AddHttpContextAccessor();
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<IAccessService, AccessService>();
        services.AddScoped<AuditService>();
        services.AddScoped<RecentPasswordService>();
        services.AddScoped<AccountService>();

        services.AddSingleton<FileStorage>();
        services.AddScoped<AttachmentService>();
        services.AddHostedService<StagedFileCleaner>();

        services.AddScoped<TopicQueries>();
        services.AddScoped<PostingService>();
        services.AddScoped<ModerationService>();
        services.AddScoped<TrashPurgeService>();
        services.AddScoped<BatchUploadService>();

        services.AddScoped<MemberQueries>();
        services.AddScoped<MembershipService>();
        services.AddScoped<MemberAdminService>();
        services.AddScoped<GroupAdminService>();

        services.AddSingleton<MailOutbox>();
        services.AddSingleton<SmtpMailTransport>();
        services.AddSingleton<PickupMailTransport>();
        // 開發環境一律不寄信，就算設定了郵件主機也一樣，避免測試時寄給真實成員。其他環境啟動時已檢查必須設定 Host
        services.AddSingleton<IMailTransport>(sp => sp.GetRequiredService<IHostEnvironment>().IsDevelopment()
            ? sp.GetRequiredService<PickupMailTransport>()
            : sp.GetRequiredService<SmtpMailTransport>());
        services.AddScoped<MemberMailer>();
        services.AddHostedService<MailWorker>();
        return services;
    }

    private static string ToAbsolute(IHostEnvironment environment, string path) =>
        string.IsNullOrWhiteSpace(path) ? path : Path.GetFullPath(path, environment.ContentRootPath);

    private static bool IsInWebRoot(IHostEnvironment environment, string path)
    {
        var webRoot = Path.Combine(environment.ContentRootPath, "wwwroot") + Path.DirectorySeparatorChar;
        return !string.IsNullOrWhiteSpace(path)
            && (ToAbsolute(environment, path) + Path.DirectorySeparatorChar).StartsWith(webRoot, StringComparison.OrdinalIgnoreCase);
    }
}

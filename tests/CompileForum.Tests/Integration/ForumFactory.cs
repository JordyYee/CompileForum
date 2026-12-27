using System.Collections.Concurrent;
using CompileForum.Web.Controllers;
using CompileForum.Web.Data;
using CompileForum.Web.Services.Mail;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CompileForum.Tests.Integration;

/// <summary>
/// 以接近正式環境的設定啟動網站，連到專用的暫時資料庫，測試結束後刪除。
/// 預設使用本機 SQL Server Express；其他環境請設定 COMPILE_TEST_SERVER。
/// </summary>
public sealed class ForumFactory : WebApplicationFactory<HomeController>, IAsyncLifetime
{
    private static readonly string SqlServer = Environment.GetEnvironmentVariable("COMPILE_TEST_SERVER") ?? @".\SQLEXPRESS";
    private readonly string _database = "CompileForum_Test_" + Guid.NewGuid().ToString("N")[..8];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "compile-forum-test-" + Guid.NewGuid().ToString("N")[..8]);

    public TestData Data { get; private set; } = null!;

    public CapturingMailTransport Mails { get; } = new();

    public string StoragePath => Path.Combine(_folder, "files");

    public string LegacyPath => Path.Combine(_folder, "upload");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(StoragePath);
        Directory.CreateDirectory(LegacyPath);
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        Data = await TestData.CreateAsync(scope.ServiceProvider, LegacyPath);
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();
        }

        await DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>直接讀寫資料庫，用來準備與檢查資料</summary>
    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public ForumClient CreateForumClient() => new(CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    }));

    public async Task<ForumClient> SignInAsync(string userName)
    {
        var client = CreateForumClient();
        var response = await client.LoginAsync(userName, Data.Password);
        Assert.True(response.StatusCode == System.Net.HttpStatusCode.Redirect, $"{userName} 登入失敗：{response.StatusCode}");
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("AllowedHosts", "localhost");
        builder.UseSetting("ConnectionStrings:Default", $"Server={SqlServer};Database={_database};Integrated Security=True;Encrypt=True;TrustServerCertificate=True");
        builder.UseSetting("Site:PublicBaseUrl", "https://localhost");
        builder.UseSetting("Site:LoginPermitPerMinute", "1000");
        builder.UseSetting("Site:BatchUploadEnabled", "true");
        builder.UseSetting("FileStorage:LegacyUploadPath", LegacyPath);
        builder.UseSetting("FileStorage:StoragePath", StoragePath);
        builder.UseSetting("FileStorage:MaxFileSizeMb", "1");
        builder.UseSetting("FileStorage:MaxTotalSizeMb", "3");
        builder.UseSetting("DataProtection:KeysPath", Path.Combine(_folder, "keys"));
        builder.UseSetting("Smtp:Host", "smtp.invalid");
        builder.UseSetting("Smtp:FromAddress", "noreply@example.com");
        builder.ConfigureTestServices(services => services.AddSingleton<IMailTransport>(Mails));
    }
}

/// <summary>不寄信，只保留內容供測試檢查</summary>
public sealed class CapturingMailTransport : IMailTransport
{
    private readonly ConcurrentQueue<OutgoingMail> _sent = new();

    public Task SendAsync(OutgoingMail mail, CancellationToken ct)
    {
        _sent.Enqueue(mail);
        return Task.CompletedTask;
    }

    public async Task<OutgoingMail> WaitForAsync(string address)
    {
        for (var i = 0; i < 100; i++)
        {
            if (_sent.LastOrDefault(m => m.ToAddress == address) is { } mail)
            {
                return mail;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("沒有寄出給 " + address + " 的信");
    }

    public bool HasMailFor(string address) => _sent.Any(m => m.ToAddress == address);
}

[CollectionDefinition(Name)]
public sealed class ForumFixtures : ICollectionFixture<ForumFactory>
{
    public const string Name = "Forum";
}

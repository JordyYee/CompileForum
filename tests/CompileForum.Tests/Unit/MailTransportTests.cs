using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace CompileForum.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class MailTransportTests
{
    [Theory]
    [InlineData("Development", typeof(PickupMailTransport))]
    [InlineData("Staging", typeof(SmtpMailTransport))]
    [InlineData("Production", typeof(SmtpMailTransport))]
    public void 寄信方式_有設定郵件主機_只有開發環境不寄出(string environmentName, Type expected)
    {
        var environment = new FakeEnvironment { EnvironmentName = environmentName };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Smtp:Host"] = "smtp.invalid", ["Smtp:FromAddress"] = "noreply@example.com" })
            .Build();
        using var services = new ServiceCollection()
            .AddSingleton<IHostEnvironment>(environment)
            .AddForumOptions(configuration, environment)
            .AddForumServices()
            .BuildServiceProvider();

        Assert.IsType(expected, services.GetRequiredService<IMailTransport>());
    }

    private sealed class FakeEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = string.Empty;

        public string ApplicationName { get; set; } = "Tests";

        public string ContentRootPath { get; set; } = Path.GetTempPath();

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

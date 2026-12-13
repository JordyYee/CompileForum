using CompileForum.Web.Infrastructure;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace CompileForum.Web.Services.Mail;

public sealed class SmtpMailTransport(IOptions<SmtpOptions> options) : IMailTransport
{
    private readonly SmtpOptions _options = options.Value;

    public async Task SendAsync(OutgoingMail mail, CancellationToken ct)
    {
        using var client = new SmtpClient { Timeout = 30_000 };
        var security = _options.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(_options.Host, _options.Port, security, ct);
        if (_options.UserName.Length > 0)
        {
            await client.AuthenticateAsync(_options.UserName, _options.Password, ct);
        }

        using var message = MailMessageFactory.Create(mail, _options);
        await client.SendAsync(new MailKit.SendRequest(message), ct);
        await client.DisconnectAsync(quit: true, ct);
    }
}

/// <summary>開發環境使用：不寄信，把信件存成 App_Data/mail 下的 .eml 檔</summary>
public sealed class PickupMailTransport(IOptions<SmtpOptions> options, IHostEnvironment environment) : IMailTransport
{
    public async Task SendAsync(OutgoingMail mail, CancellationToken ct)
    {
        var folder = Path.Combine(environment.ContentRootPath, "App_Data", "mail");
        Directory.CreateDirectory(folder);
        using var message = MailMessageFactory.Create(mail, options.Value);
        await message.WriteToAsync(Path.Combine(folder, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}.eml"), ct);
    }
}

internal static class MailMessageFactory
{
    public static MimeMessage Create(OutgoingMail mail, SmtpOptions options)
    {
        var from = options.FromAddress.Length > 0 ? options.FromAddress : "noreply@localhost";
        return new MimeMessage(
            [new MailboxAddress(options.FromName, from)],
            [new MailboxAddress(mail.ToName, mail.ToAddress)],
            mail.Subject,
            new TextPart("plain") { Text = mail.Body });
    }
}

using System.Threading.Channels;
using CompileForum.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace CompileForum.Web.Services.Mail;

/// <param name="NoticeUserId">邀請信與重設通知寄出後，要更新「最近寄出時間」的成員</param>
public sealed record OutgoingMail(string ToName, string ToAddress, string Subject, string Body, int? NoticeUserId = null);

public interface IMailTransport
{
    Task SendAsync(OutgoingMail mail, CancellationToken ct);
}

/// <summary>
/// 寄信佇列。網頁不必等待寄信完成，「忘記密碼」的回應時間也不會洩漏帳號是否存在。
/// 佇列在記憶體中，網站重新啟動時未寄出的信會遺失；成員頁顯示的「最近寄出時間」只在成功寄出後更新，可據此重寄。
/// </summary>
public sealed class MailOutbox
{
    private readonly Channel<OutgoingMail> _channel = Channel.CreateUnbounded<OutgoingMail>(new UnboundedChannelOptions { SingleReader = true });

    public ChannelReader<OutgoingMail> Reader => _channel.Reader;

    public void Enqueue(OutgoingMail mail) => _channel.Writer.TryWrite(mail);
}

public sealed class MailWorker(MailOutbox queue, IMailTransport transport, IServiceScopeFactory scopes, TimeProvider clock, ILogger<MailWorker> logger) : BackgroundService
{
    private const int MaxAttempts = 3;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var mail in queue.Reader.ReadAllAsync(stoppingToken))
        {
            if (await TrySendAsync(mail, stoppingToken) && mail.NoticeUserId is { } userId)
            {
                await MarkNoticeSentAsync(userId, stoppingToken);
            }
        }
    }

    private async Task<bool> TrySendAsync(OutgoingMail mail, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                await transport.SendAsync(mail, ct);
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 不記錄收件信箱與信件內容（SEC-LOG-03）
                logger.LogWarning(ex, "寄信失敗，主旨 {Subject}，第 {Attempt} 次，成員編號 {UserId}", mail.Subject, attempt, mail.NoticeUserId);
                await Task.Delay(TimeSpan.FromSeconds(5 * attempt), ct);
            }
        }

        return false;
    }

    private async Task MarkNoticeSentAsync(int userId, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var now = clock.GetLocalNow().DateTime;
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users
                .Where(u => u.Id == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastNoticeSentAt, now), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "更新成員 {UserId} 的寄信時間失敗", userId);
        }
    }
}

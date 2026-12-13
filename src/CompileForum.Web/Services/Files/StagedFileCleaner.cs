namespace CompileForum.Web.Services.Files;

/// <summary>每小時清除上傳後超過 24 小時還沒送出的檔案</summary>
public sealed class StagedFileCleaner(IServiceScopeFactory scopes, ILogger<StagedFileCleaner> logger) : BackgroundService
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var removed = await scope.ServiceProvider.GetRequiredService<AttachmentService>().CleanUpStagedAsync(KeepFor, stoppingToken);
                if (removed > 0)
                {
                    logger.LogInformation("已清除 {Count} 個未送出的上傳檔", removed);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "清除未送出的上傳檔失敗，下次再試");
            }
        }
    }
}

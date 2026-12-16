namespace CompileForum.Web.Services.Discussions;

/// <summary>網站啟動後 1 分鐘執行一次，之後每小時清除一次到期的已刪除項目</summary>
public sealed class TrashCleaner(IServiceScopeFactory scopes, ILogger<TrashCleaner> logger) : BackgroundService
{
    // IIS 閒置時會停止網站，只靠每小時的計時可能一直輪不到，所以啟動後先執行一次
    private static readonly TimeSpan FirstRunDelay = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(FirstRunDelay, stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<TrashCleanupService>();
                await service.MoveRemainingFilesAsync(stoppingToken);
                var (topics, posts) = await service.PurgeExpiredAsync(stoppingToken);
                if (topics + posts > 0)
                {
                    logger.LogInformation("已永久刪除到期的主題 {Topics} 個、帖子 {Posts} 則", topics, posts);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "清除到期的已刪除項目失敗，下次再試");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

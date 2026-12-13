using ExpenseTracker.Web.Services.Categorization;

namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// Runs <see cref="MonobankSyncService.RunDueAsync"/> every <see cref="MonobankSchedule.TickInterval"/>,
/// and categorizes again the operations of users left behind by a new version of the categorization.
/// One instance per database: two app instances would each make their own requests.
/// </summary>
public sealed class MonobankSyncWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider time,
    ILogger<MonobankSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(MonobankSchedule.TickInterval, time);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<CategorizationService>().RecategorizeOutdatedAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Categorizing operations again failed");
            }
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<MonobankSyncService>().RunDueAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // E.g. the database is down: log it and try again on the next tick.
                logger.LogError(ex, "Monobank sync round failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

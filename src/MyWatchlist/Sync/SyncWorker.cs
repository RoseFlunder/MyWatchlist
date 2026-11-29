using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyWatchlist.Data;

namespace MyWatchlist.Sync;

/// <summary>Runs the catalog sync on startup (unless a recent one exists) and then periodically.</summary>
public sealed class SyncWorker(
    CatalogSyncService sync,
    IDbContextFactory<AppDbContext> dbFactory,
    IOptionsMonitor<CatalogOptions> options,
    ILogger<SyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            var interval = TimeSpan.FromHours(Math.Max(0.25, options.CurrentValue.SyncIntervalHours));

            await using (var db = await dbFactory.CreateDbContextAsync(stoppingToken))
            {
                var last = await db.SyncRuns.Where(r => r.Succeeded).MaxAsync(r => (DateTime?)r.StartedAtUtc, stoppingToken);
                var providerCount = options.CurrentValue.Providers.Count;
                var syncedProviders = await db.SyncRuns.Where(r => r.Succeeded).Select(r => r.ProviderKey).Distinct().CountAsync(stoppingToken);
                if (last is not null && DateTime.UtcNow - last < interval && syncedProviders >= providerCount)
                {
                    var wait = interval - (DateTime.UtcNow - last.Value);
                    logger.LogInformation("Last sync at {Last:u}, next one in {Wait}", last, wait);
                    await Task.Delay(wait, stoppingToken);
                }
            }

            using var timer = new PeriodicTimer(interval);
            do
            {
                await sync.RunAsync(stoppingToken);
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}

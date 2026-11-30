using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyWatchlist.Data;
using MyWatchlist.Sync;
using MyWatchlist.Tmdb;

namespace MyWatchlist.App;

/// <summary>
/// Refreshes the phone's catalog directly from TMDB (works anywhere with internet).
/// Called when the app starts or comes back to the foreground; only syncs when the last sync is old enough.
/// </summary>
public sealed class CatalogSyncScheduler(
    CatalogSyncService sync,
    TmdbClient tmdb,
    IDbContextFactory<AppDbContext> dbFactory,
    IOptionsMonitor<CatalogOptions> options,
    AppSettings settings,
    ILogger<CatalogSyncScheduler> logger)
{
    public void RunIfDue() => _ = Task.Run(async () =>
    {
        try
        {
            if (await IsDueAsync()) await sync.RunAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Scheduled catalog sync failed");
        }
    });

    private async Task<bool> IsDueAsync()
    {
        if (!tmdb.IsConfigured) return false;
        var interval = TimeSpan.FromHours(Math.Max(0.25, options.CurrentValue.SyncIntervalHours));

        // At home the catalog comes from the server – no need to ask TMDB as well.
        if (settings.LastHomeCatalogUtc is { } home && DateTime.UtcNow - home < interval) return false;

        await using var db = await dbFactory.CreateDbContextAsync();
        var succeeded = db.SyncRuns.Where(r => r.Succeeded);
        var last = await succeeded.MaxAsync(r => (DateTime?)r.StartedAtUtc);
        var syncedProviders = await succeeded.Select(r => r.ProviderKey).Distinct().CountAsync();

        return last is null
            || DateTime.UtcNow - last >= interval
            || syncedProviders < options.CurrentValue.Providers.Count;
    }
}

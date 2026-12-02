using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyWatchlist.Data;
using MyWatchlist.Services;
using MyWatchlist.Tmdb;

namespace MyWatchlist.Sync;

/// <summary>
/// Pulls "what is on provider X" from TMDB's discover endpoint (data by JustWatch) and stores it in SQLite.
/// TMDB has no "date added to service", so we detect new arrivals ourselves: a title that shows up for a
/// provider for the first time after that provider's baseline sync counts as "new on the service".
/// </summary>
public sealed class CatalogSyncService(
    TmdbClient tmdb,
    IDbContextFactory<AppDbContext> dbFactory,
    IOptionsMonitor<CatalogOptions> catalogOptions,
    SyncStatus status,
    DataChanges changes,
    SeasonService seasons,
    ILogger<CatalogSyncService> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    private sealed record Feed(string Name, MediaType Type, Dictionary<string, string> Query, bool IsAiringFeed = false);

    /// <summary>Runs a full sync. Returns false if one is already running or TMDB is not configured.</summary>
    public async Task<bool> RunAsync(CancellationToken ct)
    {
        if (!tmdb.IsConfigured)
        {
            status.Update(message: "TMDB API key missing – see README.");
            return false;
        }
        if (!await _gate.WaitAsync(0, ct)) return false;

        try
        {
            status.Update(running: true, message: "Starting sync…");
            await using var db = await dbFactory.CreateDbContextAsync(ct);

            await SyncGenresAsync(db, ct);

            var summary = new List<string>();
            foreach (var provider in catalogOptions.CurrentValue.Providers)
            {
                ct.ThrowIfCancellationRequested();
                summary.Add(await SyncProviderAsync(db, provider, ct));
            }

            // Seen series: has a new season started?
            var newSeasons = await seasons.RefreshSeenSeriesAsync(m => status.Update(message: m), ct);
            if (newSeasons > 0) summary.Add($"{newSeasons} seen series with a new season");

            status.Update(running: false, message: string.Join(" · ", summary), finishedAtUtc: DateTime.UtcNow);
            changes.Notify(DataChangeKind.Catalog, byUser: false);
            return true;
        }
        catch (OperationCanceledException)
        {
            status.Update(running: false, message: "Sync cancelled.");
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Sync failed");
            status.Update(running: false, message: "Sync failed: " + ex.Message);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SyncGenresAsync(AppDbContext db, CancellationToken ct)
    {
        foreach (var type in new[] { MediaType.Movie, MediaType.Tv })
        {
            var genres = await tmdb.GetGenresAsync(type, ct);
            var existing = await db.Genres.Where(g => g.MediaType == type).ToDictionaryAsync(g => g.Id, ct);
            foreach (var g in genres)
            {
                if (existing.TryGetValue(g.Id, out var e)) e.Name = g.Name;
                else db.Genres.Add(new Genre { Id = g.Id, MediaType = type, Name = g.Name });
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private IEnumerable<Feed> BuildFeeds(ProviderOptions provider)
    {
        var opt = catalogOptions.CurrentValue;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        string D(DateOnly d) => d.ToString("yyyy-MM-dd");

        Dictionary<string, string> Base() => new()
        {
            ["with_watch_providers"] = string.Join('|', provider.TmdbProviderIds),
            ["with_watch_monetization_types"] = "flatrate",
        };

        // Movies: newest releases first, then the popular catalog.
        var m1 = Base(); m1["sort_by"] = "primary_release_date.desc"; m1["primary_release_date.lte"] = D(today);
        yield return new Feed("movies-latest", MediaType.Movie, m1);
        var m2 = Base(); m2["sort_by"] = "popularity.desc";
        yield return new Feed("movies-popular", MediaType.Movie, m2);

        // TV: series with episodes that aired recently (new seasons), new series, popular catalog.
        var t1 = Base(); t1["sort_by"] = "popularity.desc";
        t1["air_date.gte"] = D(today.AddDays(-opt.AiringWindowDays)); t1["air_date.lte"] = D(today);
        yield return new Feed("tv-airing", MediaType.Tv, t1, IsAiringFeed: true);
        var t2 = Base(); t2["sort_by"] = "first_air_date.desc"; t2["first_air_date.lte"] = D(today);
        yield return new Feed("tv-latest", MediaType.Tv, t2);
        var t3 = Base(); t3["sort_by"] = "popularity.desc";
        yield return new Feed("tv-popular", MediaType.Tv, t3);
    }

    private async Task<string> SyncProviderAsync(AppDbContext db, ProviderOptions provider, CancellationToken ct)
    {
        var opt = catalogOptions.CurrentValue;
        var now = DateTime.UtcNow;
        var baseline = !await db.SyncRuns.AnyAsync(r => r.ProviderKey == provider.Key && r.Succeeded, ct);
        var pages = baseline ? opt.BaselinePagesPerFeed : opt.PagesPerFeed;

        var run = new SyncRun { ProviderKey = provider.Key, StartedAtUtc = now, WasBaseline = baseline };
        db.SyncRuns.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            var collected = new Dictionary<(int, MediaType), (DiscoverItem Item, MediaType Type, bool Airing)>();
            foreach (var feed in BuildFeeds(provider))
            {
                for (var page = 1; page <= pages; page++)
                {
                    status.Update(message: $"{provider.Name}: {feed.Name} page {page}/{pages}");
                    var res = await tmdb.DiscoverAsync(feed.Type, feed.Query, page, ct);
                    run.RequestCount++;
                    foreach (var item in res.Results)
                    {
                        var k = (item.Id, feed.Type);
                        var airing = feed.IsAiringFeed || (collected.TryGetValue(k, out var prev) && prev.Airing);
                        collected[k] = (item, feed.Type, airing);
                    }
                    if (page >= res.TotalPages || page >= 500) break;
                }
            }

            var newCount = await UpsertAsync(db, provider.Key, collected.Values, baseline, now, ct);

            run.ItemsSeen = collected.Count;
            run.NewItems = newCount;
            run.Succeeded = true;
            run.FinishedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Synced {Provider}: {Seen} titles, {New} new (baseline={Baseline}, {Req} requests)",
                provider.Key, run.ItemsSeen, newCount, baseline, run.RequestCount);
            return baseline
                ? $"{provider.Name}: {collected.Count} titles (initial catalog)"
                : $"{provider.Name}: {collected.Count} titles, {newCount} new";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            var failed = await db.SyncRuns.FindAsync([run.Id], ct);
            if (failed is not null)
            {
                failed.Error = ex.Message;
                failed.FinishedAtUtc = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            logger.LogError(ex, "Sync of {Provider} failed", provider.Key);
            return $"{provider.Name}: failed ({ex.Message})";
        }
    }

    private static async Task<int> UpsertAsync(AppDbContext db, string providerKey,
        IEnumerable<(DiscoverItem Item, MediaType Type, bool Airing)> items, bool baseline, DateTime now, CancellationToken ct)
    {
        var list = items.ToList();
        var newCount = 0;

        foreach (var type in new[] { MediaType.Movie, MediaType.Tv })
        {
            var ofType = list.Where(x => x.Type == type).ToList();
            if (ofType.Count == 0) continue;
            var ids = ofType.Select(x => x.Item.Id).ToList();

            var existing = await db.Titles
                .Include(t => t.Availabilities.Where(a => a.ProviderKey == providerKey))
                .Where(t => t.MediaType == type && ids.Contains(t.TmdbId))
                .ToDictionaryAsync(t => t.TmdbId, ct);

            foreach (var (item, _, airing) in ofType)
            {
                if (!existing.TryGetValue(item.Id, out var title))
                {
                    title = new Title { TmdbId = item.Id, MediaType = type, CreatedAtUtc = now };
                    db.Titles.Add(title);
                    existing[item.Id] = title;
                }

                title.Name = item.DisplayName;
                title.OriginalName = item.DisplayOriginalName;
                title.OriginalLanguage = item.OriginalLanguage;
                title.Overview = item.Overview;
                title.PosterPath = item.PosterPath;
                title.BackdropPath = item.BackdropPath;
                title.ReleaseDate = item.ParsedDate;
                title.VoteAverage = item.VoteAverage;
                title.VoteCount = item.VoteCount;
                title.Popularity = item.Popularity;
                title.GenreIds = "," + string.Join(',', item.GenreIds) + (item.GenreIds.Count > 0 ? "," : "");
                title.UpdatedAtUtc = now;
                if (airing) title.LastAiringSeenAtUtc = now;

                var av = title.Availabilities.FirstOrDefault(a => a.ProviderKey == providerKey);
                if (av is null)
                {
                    title.Availabilities.Add(new Availability
                    {
                        ProviderKey = providerKey,
                        FirstSeenAtUtc = now,
                        LastSeenAtUtc = now,
                        IsBaseline = baseline,
                    });
                    if (!baseline) newCount++;
                }
                else
                {
                    av.LastSeenAtUtc = now;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return newCount;
    }
}

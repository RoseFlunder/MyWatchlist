using Microsoft.EntityFrameworkCore;
using MyWatchlist.Data;
using MyWatchlist.Tmdb;

namespace MyWatchlist.Services;

/// <summary>A season that has started airing (specials / season 0 left out).</summary>
public sealed record SeasonInfo(int Number, DateOnly AirDate, int EpisodeCount);

/// <summary>
/// Season data of series from TMDB: which seasons have aired, and when the newest one started.
/// Kept for the series you have seen, so a new season brings them back into "What's new".
/// </summary>
public sealed class SeasonService(TmdbClient tmdb, IDbContextFactory<AppDbContext> dbFactory, ILogger<SeasonService> logger)
{
    private static readonly TimeSpan RecheckAfter = TimeSpan.FromDays(7);
    private const int MaxPerRefresh = 150;

    /// <summary>Aired seasons of a series (for the title sheet); also stores them if the title is saved. Null if unavailable.</summary>
    public Task<List<SeasonInfo>?> GetSeasonsAsync(int titleId, int tmdbId, CancellationToken ct = default) => Task.Run(async () =>
    {
        if (!tmdb.IsConfigured) return null;
        try
        {
            var seasons = await LoadAsync(tmdbId, ct);
            if (titleId > 0)
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                if (await db.Titles.FindAsync([titleId], ct) is { } title)
                {
                    Store(title, seasons, DateTime.UtcNow);
                    await db.SaveChangesAsync(ct);
                }
            }
            return seasons;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogInformation("Seasons unavailable: {Message}", ex.Message);
            return null;
        }
    }, ct);

    /// <summary>
    /// Updates the season data of seen series: never checked, not checked for a week, or with episodes
    /// aired since the last check. Returns how many now have a season you haven't seen.
    /// </summary>
    public async Task<int> RefreshSeenSeriesAsync(Action<string>? progress, CancellationToken ct)
    {
        if (!tmdb.IsConfigured) return 0;
        var now = DateTime.UtcNow;
        var recheck = now - RecheckAfter;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var due = await db.Titles
            .Where(t => t.MediaType == MediaType.Tv && t.SeenAtUtc != null
                        && (t.SeasonsCheckedAtUtc == null || t.SeasonsCheckedAtUtc < recheck || t.LastAiringSeenAtUtc > t.SeasonsCheckedAtUtc))
            .OrderBy(t => t.SeasonsCheckedAtUtc != null).ThenBy(t => t.SeasonsCheckedAtUtc)
            .Take(MaxPerRefresh)
            .ToListAsync(ct);

        var done = 0;
        foreach (var title in due)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke($"Checking seasons of your series… {++done}/{due.Count}");
            try
            {
                Store(title, await LoadAsync(title.TmdbId, ct), now);
            }
            catch (HttpRequestException ex)
            {
                logger.LogInformation("Seasons of {Name} unavailable: {Message}", title.Name, ex.Message);
                title.SeasonsCheckedAtUtc = now; // try again next week, not on every sync
            }
            if (done % 20 == 0) await db.SaveChangesAsync(ct);
        }
        await db.SaveChangesAsync(ct);

        return await db.Titles.CountAsync(t => t.MediaType == MediaType.Tv && t.SeenAtUtc != null && t.LatestSeason != null
            && (t.SeenSeasons != null ? t.LatestSeason > t.SeenSeasons : t.LatestSeasonStartUtc > t.SeenAtUtc), ct);
    }

    private async Task<List<SeasonInfo>> LoadAsync(int tmdbId, CancellationToken ct)
    {
        var details = await tmdb.GetTvDetailsAsync(tmdbId, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return details.Seasons
            .Where(s => s.SeasonNumber > 0 && DateOnly.TryParse(s.AirDate, out var d) && d <= today)
            .Select(s => new SeasonInfo(s.SeasonNumber, DateOnly.Parse(s.AirDate!), s.EpisodeCount))
            .OrderBy(s => s.Number)
            .ToList();
    }

    private static void Store(Title title, List<SeasonInfo> seasons, DateTime now)
    {
        var latest = seasons.LastOrDefault();
        int? number = latest?.Number;
        DateTime? start = latest is null ? null : latest.AirDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        if (title.LatestSeason != number || title.LatestSeasonStartUtc != start)
        {
            title.LatestSeason = number;
            title.LatestSeasonStartUtc = start;
            title.UpdatedAtUtc = now; // phones pull it with the catalog
        }
        title.SeasonsCheckedAtUtc = now;
    }
}

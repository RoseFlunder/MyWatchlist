using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using Microsoft.Extensions.Options;
using MyWatchlist.Data;
using MyWatchlist.Sync;

namespace MyWatchlist.Services;

public enum CatalogView
{
    /// <summary>Default: detected new arrivals + fresh releases (last <see cref="CatalogOptions.WhatsNewDays"/> days), newest first.</summary>
    WhatsNew,
    /// <summary>Series with episodes that aired recently.</summary>
    Airing,
    /// <summary>Available and not seen yet, best ranked first.</summary>
    Unseen,
    Popular,
    Watchlist,
    Seen,
    /// <summary>All saved titles, whatever service they are on (offline fallback of the title search).</summary>
    Search,
}

public sealed record CatalogQuery(
    CatalogView View,
    /// <summary>Only titles on these services; null = any service.</summary>
    IReadOnlyCollection<string>? ProviderKeys = null,
    MediaType? MediaType = null,
    string? Genre = null,
    /// <summary>Leave out titles having any of these genres (by name).</summary>
    IReadOnlyCollection<string>? ExcludeGenres = null,
    string? Search = null,
    bool HideObscure = true,
    bool HideSeen = false,
    CatalogSort Sort = CatalogSort.Default,
    int Skip = 0,
    int Take = 48);

public enum CatalogSort
{
    /// <summary>The view's own order (e.g. newest first for What's new, best ranked for To watch).</summary>
    Default,
    ReleaseDate,
    /// <summary>TMDB score weighted by vote count.</summary>
    Rating,
    Popularity,
    Title,
    MyRating,
    SeenDate,
}

public sealed record ProviderBadge(string Key, bool IsNew);

public sealed class TitleView
{
    /// <summary>Local database id; 0 for a search result that hasn't been saved yet.</summary>
    public int Id { get; set; }
    public int TmdbId { get; init; }
    public MediaType MediaType { get; init; }
    public string Name { get; init; } = "";
    public string? OriginalName { get; init; }
    public string? Overview { get; init; }
    public string? PosterPath { get; init; }
    public string? BackdropPath { get; init; }
    public DateOnly? ReleaseDate { get; init; }
    public double VoteAverage { get; init; }
    public int VoteCount { get; init; }
    public string GenreIds { get; init; } = "";
    public bool OnWatchlist { get; set; }
    public DateTime? SeenAtUtc { get; set; }
    public int? MyRating { get; set; }
    public double Popularity { get; init; }
    /// <summary>When this title was detected as newly added to a (filtered) service, if within the "new" window.</summary>
    public DateTime? NewSinceUtc { get; init; }
    public List<ProviderBadge> Providers { get; init; } = [];

    /// <summary>Where it streams (loaded on demand from TMDB; null = not loaded or unavailable).</summary>
    public StreamingInfo? Streaming { get; set; }
    public bool StreamingChecked { get; set; }

    /// <summary>The date that makes this title "new": when it was added, else its release date.</summary>
    public DateOnly? NewnessDate =>
        NewSeason is not null && LatestSeasonStartUtc is { } season ? DateOnly.FromDateTime(season)
        : NewSinceUtc is { } d ? DateOnly.FromDateTime(d) : ReleaseDate;

    public bool IsSeen => SeenAtUtc is not null;

    // --- series seasons ---
    public int? SeenSeasons { get; set; }
    public int? LatestSeason { get; set; }
    public DateTime? LatestSeasonStartUtc { get; set; }

    /// <summary>Seen series whose newest season you haven't seen: that season's number (see <see cref="TitleRules.HasUnseenNewSeason"/>).</summary>
    public int? NewSeason => MediaType == MediaType.Tv && SeenAtUtc is { } seen && LatestSeason is { } latest
        && (SeenSeasons is { } s ? latest > s : LatestSeasonStartUtc > seen) ? latest : null;

    /// <summary>Seen up to which season (best guess for series marked seen as a whole).</summary>
    public int? SeenUpToSeason => !IsSeen ? null : SeenSeasons ?? (NewSeason is { } n ? n - 1 : LatestSeason);
    public bool IsNew => Providers.Any(p => p.IsNew);
}

public sealed class CatalogService(IDbContextFactory<AppDbContext> dbFactory, IOptionsMonitor<CatalogOptions> options,
    ILogger<CatalogService>? logger = null)
{
    /// <summary>List queries slower than this are logged (to spot slow phones).</summary>
    private static readonly TimeSpan SlowQuery = TimeSpan.FromMilliseconds(250);

    // Bayesian "weighted rating" (IMDb style) so a 9.5 with 3 votes doesn't beat an 8.4 with 20k votes.
    private const double MinVotesForRanking = 100;
    private const double MeanVote = 6.5;

    public async Task<List<TitleView>> QueryAsync(CatalogQuery q, CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var result = await RunQueryAsync(q, ct);
        var took = System.Diagnostics.Stopwatch.GetElapsedTime(started);
        if (took >= SlowQuery)
            logger?.LogInformation("Slow list query: {View} took {Ms:0} ms for {Count} titles (skip {Skip})", q.View, took.TotalMilliseconds, result.Count, q.Skip);
        else
            logger?.LogDebug("List query {View}: {Ms:0} ms, {Count} titles", q.View, took.TotalMilliseconds, result.Count);
        return result;
    }

    private async Task<List<TitleView>> RunQueryAsync(CatalogQuery q, CancellationToken ct)
    {
        var opt = options.CurrentValue;
        var now = DateTime.UtcNow;
        var staleCutoff = now.AddDays(-opt.StaleAfterDays);
        var newCutoff = now.AddDays(-opt.NewArrivalDays);
        var today = DateOnly.FromDateTime(now);
        var keys = q.ProviderKeys?.Distinct().ToList();

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var titles = db.Titles.AsNoTracking();

        // Availability filter (watchlist / seen / search show everything, even titles not on your services).
        var anyService = q.View is CatalogView.Watchlist or CatalogView.Seen or CatalogView.Search;
        if (!anyService)
            titles = titles.Where(t => t.Availabilities.Any(a => a.LastSeenAtUtc >= staleCutoff && (keys == null || keys.Contains(a.ProviderKey))));
        else if (keys != null)
            titles = titles.Where(t => t.Availabilities.Any(a => keys.Contains(a.ProviderKey)));

        if (q.MediaType is { } mt) titles = titles.Where(t => t.MediaType == mt);
        if (!string.IsNullOrEmpty(q.Genre))
        {
            // Movie and TV genres have different ids for the same name, so filter by name.
            var tokens = await db.Genres.Where(g => g.Name == q.Genre).Select(g => "," + g.Id + ",").Distinct().ToListAsync(ct);
            titles = titles.Where(t => tokens.Any(tok => t.GenreIds.Contains(tok)));
        }
        if (q.ExcludeGenres is { Count: > 0 } excluded)
        {
            var names = excluded.ToList();
            var tokens = await db.Genres.Where(g => names.Contains(g.Name)).Select(g => "," + g.Id + ",").Distinct().ToListAsync(ct);
            titles = titles.Where(t => !tokens.Any(tok => t.GenreIds.Contains(tok)));
        }
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = $"%{q.Search.Trim()}%";
            titles = titles.Where(t => EF.Functions.Like(t.Name, pattern) || (t.OriginalName != null && EF.Functions.Like(t.OriginalName, pattern)));
        }
        if (q.HideObscure && !anyService)
            titles = titles.Where(t => t.PosterPath != null && (t.VoteCount >= 5 || t.Popularity >= 8));
        if (q.HideSeen && q.View is CatalogView.WhatsNew or CatalogView.Airing)
            // Seen series with a season you haven't seen still count as new.
            titles = titles.Where(TitleRules.NotSeen.OrElse(TitleRules.HasUnseenNewSeason));
        else if (q.HideSeen && q.View != CatalogView.Seen)
            titles = titles.Where(TitleRules.NotSeen);

        IQueryable<TitleView> Project(IQueryable<Title> source) => source.Select(t => new TitleView
        {
            Id = t.Id,
            TmdbId = t.TmdbId,
            MediaType = t.MediaType,
            Name = t.Name,
            OriginalName = t.OriginalName,
            Overview = t.Overview,
            PosterPath = t.PosterPath,
            BackdropPath = t.BackdropPath,
            ReleaseDate = t.ReleaseDate,
            VoteAverage = t.VoteAverage,
            VoteCount = t.VoteCount,
            Popularity = t.Popularity,
            GenreIds = t.GenreIds,
            OnWatchlist = t.OnWatchlist,
            SeenAtUtc = t.SeenAtUtc,
            MyRating = t.MyRating,
            SeenSeasons = t.SeenSeasons,
            LatestSeason = t.LatestSeason,
            LatestSeasonStartUtc = t.LatestSeasonStartUtc,
            NewSinceUtc = t.Availabilities
                .Where(a => !a.IsBaseline && a.FirstSeenAtUtc >= newCutoff && (keys == null || keys.Contains(a.ProviderKey)))
                .Max(a => (DateTime?)a.FirstSeenAtUtc),
            Providers = t.Availabilities
                .Where(a => a.LastSeenAtUtc >= staleCutoff)
                .Select(a => new ProviderBadge(a.ProviderKey, !a.IsBaseline && a.FirstSeenAtUtc >= newCutoff))
                .ToList(),
        });

        if (q.View == CatalogView.WhatsNew)
        {
            // Mixes two date sources (added-at vs. release date), so the candidate set (a few hundred at most) is sorted in memory.
            var releasedFrom = today.AddDays(-opt.WhatsNewDays);
            var seasonFrom = now.AddDays(-opt.WhatsNewDays);
            Expression<Func<Title, bool>> seasonStartedRecently = t => t.LatestSeasonStartUtc >= seasonFrom;
            Expression<Func<Title, bool>> newOnServiceOrReleased = t =>
                t.Availabilities.Any(a => !a.IsBaseline && a.FirstSeenAtUtc >= newCutoff && (keys == null || keys.Contains(a.ProviderKey)))
                || (t.ReleaseDate != null && t.ReleaseDate <= today && t.ReleaseDate >= releasedFrom);
            var candidates = await Project(titles.Where(
                    TitleRules.HasUnseenNewSeason.AndAlso(seasonStartedRecently).OrElse(newOnServiceOrReleased)))
                .ToListAsync(ct);
            IOrderedEnumerable<TitleView> sorted = q.Sort switch
            {
                CatalogSort.ReleaseDate => candidates.OrderByDescending(v => v.ReleaseDate),
                CatalogSort.Rating => candidates.OrderByDescending(v => WeightedRating(v.VoteCount, v.VoteAverage)),
                CatalogSort.Popularity => candidates.OrderByDescending(v => v.Popularity),
                CatalogSort.Title => candidates.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase),
                CatalogSort.MyRating => candidates.OrderByDescending(v => v.MyRating),
                CatalogSort.SeenDate => candidates.OrderByDescending(v => v.SeenAtUtc),
                _ => candidates.OrderByDescending(v => v.NewnessDate).ThenByDescending(v => v.NewSinceUtc is not null),
            };
            return sorted.ThenByDescending(v => v.Popularity)
                .Skip(q.Skip).Take(q.Take)
                .ToList();
        }

        // 1) which titles belong to the view
        titles = q.View switch
        {
            CatalogView.Airing => titles.Where(t => t.MediaType == MediaType.Tv && t.LastAiringSeenAtUtc >= now.AddDays(-3)),
            CatalogView.Unseen => titles.Where(TitleRules.NotSeen),
            CatalogView.Watchlist => titles.Where(t => t.OnWatchlist),
            CatalogView.Seen => titles.Where(t => t.SeenAtUtc != null),
            _ => titles,
        };

        // 2) order: the chosen sort, or the view's natural order
        var ordered = q.Sort switch
        {
            CatalogSort.ReleaseDate => titles.OrderByDescending(t => t.ReleaseDate),
            CatalogSort.Rating => OrderByWeightedRating(titles),
            CatalogSort.Popularity => titles.OrderByDescending(t => t.Popularity),
            CatalogSort.Title => titles.OrderBy(t => t.Name),
            CatalogSort.MyRating => titles.OrderByDescending(t => t.MyRating),
            CatalogSort.SeenDate => titles.OrderByDescending(t => t.SeenAtUtc),
            _ => q.View switch
            {
                CatalogView.Unseen => OrderByWeightedRating(titles),
                CatalogView.Watchlist => titles.OrderBy(t => t.SeenAtUtc != null).ThenByDescending(t => t.UpdatedAtUtc),
                CatalogView.Seen => titles.OrderByDescending(t => t.MyRating).ThenByDescending(t => t.SeenAtUtc),
                _ => titles.OrderByDescending(t => t.Popularity),
            },
        };

        return await Project(ordered.ThenByDescending(t => t.Popularity).ThenBy(t => t.Id).Skip(q.Skip).Take(q.Take)).ToListAsync(ct);
    }

    private static IOrderedQueryable<Title> OrderByWeightedRating(IQueryable<Title> titles) =>
        titles.OrderByDescending(t => t.VoteCount / (t.VoteCount + MinVotesForRanking) * t.VoteAverage
                                      + MinVotesForRanking / (t.VoteCount + MinVotesForRanking) * MeanVote);

    private static double WeightedRating(int voteCount, double voteAverage) =>
        voteCount / (voteCount + MinVotesForRanking) * voteAverage + MinVotesForRanking / (voteCount + MinVotesForRanking) * MeanVote;

    public async Task<Dictionary<(int, MediaType), string>> GetGenresAsync(CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Genres.AsNoTracking().ToDictionaryAsync(g => (g.Id, g.MediaType), g => g.Name, ct);
    }

    public async Task<List<string>> GetGenreNamesAsync(MediaType? type, CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var q = db.Genres.AsNoTracking();
        if (type is { } t) q = q.Where(g => g.MediaType == t);
        return await q.Select(g => g.Name).Distinct().OrderBy(n => n).ToListAsync(ct);
    }

    // Every personal change stamps the changed field group (watchlist / seen / rating, for "newest wins" per part),
    // PersonalUpdatedAtUtc (latest of them) and PersonalSeq (for "what changed since").

    /// <summary>Raised after watchlist / seen / rating or a shared setting changed (the app uses it to push changes home soon).</summary>
    public event Action? PersonalDataChanged;

    public const string MyServicesSetting = "my-services";

    /// <summary>
    /// Keys of the services you subscribe to (shared by the household, synced via the home server).
    /// Until chosen once: the services marked <see cref="ProviderOptions.Subscribed"/> in the configuration.
    /// </summary>
    public async Task<HashSet<string>> GetMyServicesAsync(CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        var providers = options.CurrentValue.Providers;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var setting = await db.SharedSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == MyServicesSetting, ct);
        var keys = setting is null
            ? providers.Where(p => p.Subscribed).Select(p => p.Key)
            : setting.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return keys.Where(k => providers.Any(p => p.Key == k)).ToHashSet();
    }

    public async Task SetMyServicesAsync(IEnumerable<string> keys, CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        var value = string.Join(',', keys.Distinct().Order());
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var setting = await db.SharedSettings.FindAsync([MyServicesSetting], ct);
        if (setting is null)
        {
            setting = new SharedSetting { Key = MyServicesSetting };
            db.SharedSettings.Add(setting);
        }
        setting.Value = value;
        setting.UpdatedAtUtc = DateTime.UtcNow;
        setting.Seq = PersonalSeqClock.Next();
        await db.SaveChangesAsync(ct);
        PersonalDataChanged?.Invoke();
    }

    /// <summary>Series: seen up to <paramref name="seasons"/> (marks it seen if it wasn't). Returns when it counts as seen.</summary>
    public async Task<DateTime?> SetSeenSeasonsAsync(int titleId, int seasons, CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        if (seasons < 1) throw new ArgumentOutOfRangeException(nameof(seasons));
        var (now, seq) = (DateTime.UtcNow, PersonalSeqClock.Next());
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Titles.Where(t => t.Id == titleId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.SeenSeasons, seasons)
                .SetProperty(t => t.SeenAtUtc, t => t.SeenAtUtc ?? now)
                .SetProperty(t => t.SeenUpdatedAtUtc, now)
                .SetProperty(t => t.PersonalUpdatedAtUtc, now)
                .SetProperty(t => t.PersonalSeq, seq), ct);
        PersonalDataChanged?.Invoke();
        return await db.Titles.Where(t => t.Id == titleId).Select(t => t.SeenAtUtc).FirstOrDefaultAsync(ct);
    }

    public async Task SetWatchlistAsync(int titleId, bool on, CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        var (now, seq) = (DateTime.UtcNow, PersonalSeqClock.Next());
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Titles.Where(t => t.Id == titleId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.OnWatchlist, on)
                .SetProperty(t => t.WatchlistUpdatedAtUtc, now)
                .SetProperty(t => t.PersonalUpdatedAtUtc, now)
                .SetProperty(t => t.PersonalSeq, seq), ct);
        PersonalDataChanged?.Invoke();
    }

    /// <summary>Marks a title seen (now) or unseen. Unseen also clears your rating.</summary>
    public async Task<DateTime?> SetSeenAsync(int titleId, bool seen, CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        var (now, seq) = (DateTime.UtcNow, PersonalSeqClock.Next());
        DateTime? value = seen ? now : null;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (seen)
            await db.Titles.Where(t => t.Id == titleId && t.SeenAtUtc == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.SeenAtUtc, value)
                    .SetProperty(t => t.SeenSeasons, (int?)null) // all seasons aired so far
                    .SetProperty(t => t.SeenUpdatedAtUtc, now)
                    .SetProperty(t => t.PersonalUpdatedAtUtc, now)
                    .SetProperty(t => t.PersonalSeq, seq), ct);
        else
            await db.Titles.Where(t => t.Id == titleId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.SeenAtUtc, (DateTime?)null)
                    .SetProperty(t => t.MyRating, (int?)null)
                    .SetProperty(t => t.SeenSeasons, (int?)null)
                    .SetProperty(t => t.SeenUpdatedAtUtc, now)
                    .SetProperty(t => t.RatingUpdatedAtUtc, now)
                    .SetProperty(t => t.PersonalUpdatedAtUtc, now)
                    .SetProperty(t => t.PersonalSeq, seq), ct);
        PersonalDataChanged?.Invoke();
        return value;
    }

    /// <summary>Sets your 1..10 rating (null clears it). Rating something also marks it seen.</summary>
    public async Task SetRatingAsync(int titleId, int? rating, CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        if (rating is < 1 or > 10) throw new ArgumentOutOfRangeException(nameof(rating));
        var (now, seq) = (DateTime.UtcNow, PersonalSeqClock.Next());
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Titles.Where(t => t.Id == titleId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.MyRating, rating)
                .SetProperty(t => t.SeenAtUtc, t => rating != null && t.SeenAtUtc == null ? now : t.SeenAtUtc)
                .SetProperty(t => t.SeenUpdatedAtUtc, t => rating != null && t.SeenAtUtc == null ? now : t.SeenUpdatedAtUtc)
                .SetProperty(t => t.RatingUpdatedAtUtc, now)
                .SetProperty(t => t.PersonalUpdatedAtUtc, now)
                .SetProperty(t => t.PersonalSeq, seq), ct);
        PersonalDataChanged?.Invoke();
    }

    public async Task<List<SyncRun>> GetRecentSyncRunsAsync(int take = 20, CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.SyncRuns.AsNoTracking().OrderByDescending(r => r.StartedAtUtc).Take(take).ToListAsync(ct);
    }

    public async Task<(int Titles, int Seen, int Watchlist)> GetStatsAsync(CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await db.Titles.CountAsync(ct),
                await db.Titles.CountAsync(t => t.SeenAtUtc != null, ct),
                await db.Titles.CountAsync(t => t.OnWatchlist, ct));
    }
}

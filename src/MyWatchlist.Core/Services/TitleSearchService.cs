using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyWatchlist.Data;
using MyWatchlist.Sync;
using MyWatchlist.Tmdb;

namespace MyWatchlist.Services;

public sealed record SearchResult(List<TitleView> Titles, bool Online, string? Error)
{
    /// <summary>People matching the search (actors, directors, …); empty offline.</summary>
    public List<PersonHit> People { get; init; } = [];
}

/// <summary>A person found by search; <see cref="KnownFor"/> is a short "known for" line.</summary>
public sealed record PersonHit(int Id, string Name, string? ProfilePath, string? Department, string KnownFor);

/// <summary>Where a title can be watched in the configured region.</summary>
public sealed record StreamingInfo(
    List<ProviderOptions> OnYourServices,
    List<string> AlsoStreaming,
    List<string> RentOrBuy,
    string? Link);

/// <summary>
/// Title and person search across all of TMDB (not only what's on your services), plus "where to watch" per title.
/// Falls back to the titles saved locally when TMDB isn't reachable (e.g. the app without internet).
/// </summary>
public sealed class TitleSearchService(
    TmdbClient tmdb,
    CatalogService catalog,
    IDbContextFactory<AppDbContext> dbFactory,
    IOptionsMonitor<CatalogOptions> options,
    ILogger<TitleSearchService> logger)
{
    // All TMDB calls run off the caller's thread: in the Android app the UI thread must not drive HTTP.

    public Task<SearchResult> SearchAsync(string query, CancellationToken ct = default) => Task.Run(async () =>
    {
        query = query.Trim();
        if (query.Length < 2) return new SearchResult([], true, null);

        if (tmdb.IsConfigured)
        {
            try
            {
                var res = await tmdb.SearchMultiAsync(query, 1, ct);
                var hits = res.Results
                    .Where(r => r.MediaType is "movie" or "tv" && !string.IsNullOrWhiteSpace(r.DisplayName))
                    .Select(r => ToView(r, r.MediaType == "movie" ? MediaType.Movie : MediaType.Tv))
                    .ToList();
                var people = res.Results
                    .Where(r => r.MediaType == "person" && !string.IsNullOrWhiteSpace(r.Name))
                    .Select(r => new PersonHit(r.Id, r.Name!, r.ProfilePath, r.KnownForDepartment,
                        string.Join(", ", r.KnownFor.Select(k => k.DisplayName).Where(n => n != "(untitled)").Take(2))))
                    .Take(8)
                    .ToList();

                // Searching for a person: also show their best-known titles right away.
                if (people.Count > 0 && res.Results.FirstOrDefault()?.MediaType == "person")
                {
                    var known = res.Results.First().KnownFor
                        .Where(r => r.MediaType is "movie" or "tv")
                        .Select(r => ToView(r, r.MediaType == "movie" ? MediaType.Movie : MediaType.Tv))
                        .Where(k => !hits.Any(h => h.TmdbId == k.TmdbId && h.MediaType == k.MediaType));
                    hits = [.. known, .. hits];
                }

                await MergeLocalStateAsync(hits, ct);
                return new SearchResult(hits, true, null) { People = people };
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogInformation("TMDB search failed, searching local titles: {Message}", ex.Message);
            }
        }

        // Offline (or no TMDB key): search what's already saved on this device / server.
        var local = await catalog.QueryAsync(new CatalogQuery(CatalogView.Search, Search: query, HideObscure: false, Take: 60), ct);
        return new SearchResult(local, false, tmdb.IsConfigured ? "TMDB not reachable – showing saved titles only." : null);
    }, ct);

    // TV genres where people mostly appear as themselves, not in a role: documentary, talk, news, reality.
    private static readonly HashSet<int> NonFictionTvGenres = [99, 10767, 10763, 10764];

    /// <summary>Movies and series a person acted in, directed, wrote or created – most popular first.</summary>
    public Task<SearchResult> GetPersonTitlesAsync(int personId, CancellationToken ct = default) => Task.Run(async () =>
    {
        if (!tmdb.IsConfigured) return new SearchResult([], false, "TMDB not configured.");
        try
        {
            var credits = await tmdb.GetPersonCreditsAsync(personId, ct);
            var crew = credits.Crew.Where(c => c.Job is "Director" or "Screenplay" or "Writer" or "Creator" or "Novel");
            // Series only with a real part in them, not a guest spot in one or two episodes.
            var cast = credits.Cast.Where(r => r.MediaType != "tv" || r.EpisodeCount is null or >= 3);
            var titles = cast.Concat(crew)
                .Where(r => r.MediaType is "movie" or "tv" && !string.IsNullOrWhiteSpace(r.DisplayName))
                .Where(r => r.MediaType == "movie" || !r.GenreIds.Any(NonFictionTvGenres.Contains))
                .Where(r => !IsSelf(r.Character))
                .DistinctBy(r => (r.Id, r.MediaType))
                // Best known first (vote count), upcoming ones by popularity in between.
                .OrderByDescending(r => Math.Max(r.VoteCount, r.Popularity * 10))
                .Take(80)
                .Select(r => ToView(r, r.MediaType == "movie" ? MediaType.Movie : MediaType.Tv))
                .ToList();
            await MergeLocalStateAsync(titles, ct);
            return new SearchResult(titles, true, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogInformation("TMDB person credits failed: {Message}", ex.Message);
            return new SearchResult([], false, "TMDB not reachable.");
        }
    }, ct);

    private static bool IsSelf(string? character) =>
        character is not null && (character.StartsWith("Self", StringComparison.OrdinalIgnoreCase)
            || character.StartsWith("Himself", StringComparison.OrdinalIgnoreCase)
            || character.StartsWith("Herself", StringComparison.OrdinalIgnoreCase)
            || character.StartsWith("Themselves", StringComparison.OrdinalIgnoreCase));

    /// <summary>Saves a search result as a title (catalog data only), so it can be put on the watchlist, rated, synced.</summary>
    public async Task<int> EnsureSavedAsync(TitleView view, CancellationToken ct = default)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        if (view.Id > 0) return view.Id;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var title = await db.Titles.FirstOrDefaultAsync(t => t.TmdbId == view.TmdbId && t.MediaType == view.MediaType, ct);
        if (title is null)
        {
            var now = DateTime.UtcNow;
            title = new Title { TmdbId = view.TmdbId, MediaType = view.MediaType, CreatedAtUtc = now, UpdatedAtUtc = now };
            new TitleSnapshot(view.TmdbId, view.MediaType, view.Name, view.OriginalName, null, view.Overview, view.PosterPath,
                view.BackdropPath, view.ReleaseDate, view.VoteAverage, view.VoteCount, view.Popularity, view.GenreIds).ApplyTo(title);
            db.Titles.Add(title);
            await db.SaveChangesAsync(ct);
        }
        view.Id = title.Id;
        return title.Id;
    }

    /// <summary>
    /// Looks up where the title streams in the configured region. If it's on one of your services,
    /// that is recorded too, so the title also shows up in the lists filtered by service.
    /// </summary>
    public Task<StreamingInfo?> GetStreamingAsync(TitleView view, CancellationToken ct = default) => Task.Run(async () =>
    {
        if (!tmdb.IsConfigured) return null;
        WatchProviderRegion? region;
        try
        {
            var res = await tmdb.GetWatchProvidersAsync(view.MediaType, view.TmdbId, ct);
            region = res.Results.GetValueOrDefault(tmdb.Options.Region);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogInformation("Watch providers unavailable: {Message}", ex.Message);
            return null;
        }
        if (region is null) return new StreamingInfo([], [], [], null);

        var providers = options.CurrentValue.Providers;
        var streamingIds = region.Flatrate.Concat(region.Free).Concat(region.Ads).Select(p => p.ProviderId).ToHashSet();
        var ours = providers.Where(p => p.TmdbProviderIds.Any(streamingIds.Contains)).ToList();
        var ourIds = providers.SelectMany(p => p.TmdbProviderIds).ToHashSet();

        static List<string> Names(IEnumerable<WatchProvider> list) =>
            list.OrderBy(p => p.DisplayPriority).Select(p => p.ProviderName).Distinct().ToList();

        var info = new StreamingInfo(
            ours,
            Names(region.Flatrate.Concat(region.Free).Concat(region.Ads).Where(p => !ourIds.Contains(p.ProviderId))),
            Names(region.Rent.Concat(region.Buy)),
            region.Link);

        if (ours.Count > 0 && view.Id > 0) await RecordAvailabilityAsync(view.Id, ours, ct);
        return info;
    }, ct);

    /// <summary>Puts streaming info on a view (call on the UI's thread – the view may be rendering).</summary>
    public static void Apply(TitleView view, StreamingInfo? info)
    {
        view.Streaming = info;
        view.StreamingChecked = true;
        if (info is null) return;
        foreach (var p in info.OnYourServices)
            if (!view.Providers.Any(b => b.Key == p.Key))
                view.Providers.Add(new ProviderBadge(p.Key, false));
    }

    /// <summary>Streaming info for many results, at most a few requests at a time; <paramref name="onEach"/> per result.</summary>
    public async Task LoadStreamingAsync(IReadOnlyList<TitleView> views, Func<TitleView, StreamingInfo?, Task> onEach, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(5);
        await Task.WhenAll(views.Select(async v =>
        {
            await gate.WaitAsync(ct);
            try { await onEach(v, await GetStreamingAsync(v, ct)); }
            finally { gate.Release(); }
        }));
    }

    /// <summary>For a just-saved search result: record the services it was found on, so it appears in their lists.</summary>
    public Task RememberServicesAsync(TitleView view, CancellationToken ct = default) =>
        view is { Id: > 0, Streaming.OnYourServices.Count: > 0 }
            ? RecordAvailabilityAsync(view.Id, view.Streaming.OnYourServices, ct)
            : Task.CompletedTask;

    private async Task RecordAvailabilityAsync(int titleId, List<ProviderOptions> ours, CancellationToken ct)
    {
        await OffUiThread.Switch(); // SQLite blocks: keep it off the app's UI thread
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var title = await db.Titles.Include(t => t.Availabilities).FirstOrDefaultAsync(t => t.Id == titleId, ct);
        if (title is null) return;
        var now = DateTime.UtcNow;
        foreach (var p in ours)
        {
            var av = title.Availabilities.FirstOrDefault(a => a.ProviderKey == p.Key);
            if (av is null)
            {
                // Found by search, not by watching the service: don't flag it as "new on service".
                title.Availabilities.Add(new Availability { ProviderKey = p.Key, FirstSeenAtUtc = now, LastSeenAtUtc = now, IsBaseline = true });
            }
            else
            {
                av.LastSeenAtUtc = now;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private static TitleView ToView(DiscoverItem r, MediaType type) => new()
    {
        TmdbId = r.Id,
        MediaType = type,
        Name = r.DisplayName,
        OriginalName = r.DisplayOriginalName,
        Overview = r.Overview,
        PosterPath = r.PosterPath,
        BackdropPath = r.BackdropPath,
        ReleaseDate = r.ParsedDate,
        VoteAverage = r.VoteAverage,
        VoteCount = r.VoteCount,
        Popularity = r.Popularity,
        GenreIds = "," + string.Join(',', r.GenreIds) + (r.GenreIds.Count > 0 ? "," : ""),
    };

    /// <summary>Adds what's known locally: database id, watchlist/seen/rating, service badges.</summary>
    private async Task MergeLocalStateAsync(List<TitleView> hits, CancellationToken ct)
    {
        if (hits.Count == 0) return;
        var staleCutoff = DateTime.UtcNow.AddDays(-options.CurrentValue.StaleAfterDays);
        var ids = hits.Select(h => h.TmdbId).Distinct().ToList();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var known = await db.Titles.AsNoTracking()
            .Where(t => ids.Contains(t.TmdbId))
            .Select(t => new
            {
                t.Id, t.TmdbId, t.MediaType, t.OnWatchlist, t.SeenAtUtc, t.MyRating, t.SeenSeasons, t.LatestSeason, t.LatestSeasonStartUtc,
                Providers = t.Availabilities.Where(a => a.LastSeenAtUtc >= staleCutoff).Select(a => a.ProviderKey).ToList(),
            })
            .ToListAsync(ct);

        foreach (var h in hits)
        {
            var k = known.FirstOrDefault(x => x.TmdbId == h.TmdbId && x.MediaType == h.MediaType);
            if (k is null) continue;
            h.Id = k.Id;
            h.OnWatchlist = k.OnWatchlist;
            h.SeenAtUtc = k.SeenAtUtc;
            h.MyRating = k.MyRating;
            h.SeenSeasons = k.SeenSeasons;
            h.LatestSeason = k.LatestSeason;
            h.LatestSeasonStartUtc = k.LatestSeasonStartUtc;
            h.Providers.AddRange(k.Providers.Select(p => new ProviderBadge(p, false)));
        }
    }
}

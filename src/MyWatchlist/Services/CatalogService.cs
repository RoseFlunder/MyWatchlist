using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyWatchlist.Data;

namespace MyWatchlist.Services;

public enum CatalogView
{
    /// <summary>Default: detected new arrivals + fresh releases (last <see cref="CatalogOptions.WhatsNewDays"/> days), newest first.</summary>
    WhatsNew,
    /// <summary>Titles that appeared on a service after its first (baseline) sync.</summary>
    New,
    /// <summary>Recently released titles (release / first air date).</summary>
    Latest,
    /// <summary>Series with episodes that aired recently.</summary>
    Airing,
    /// <summary>Available and not seen yet, best ranked first.</summary>
    Unseen,
    Popular,
    Watchlist,
    Seen,
}

public sealed record CatalogQuery(
    CatalogView View,
    string? ProviderKey = null,
    MediaType? MediaType = null,
    string? Genre = null,
    string? Search = null,
    bool HideObscure = true,
    bool HideSeen = false,
    int Skip = 0,
    int Take = 48);

public sealed record ProviderBadge(string Key, bool IsNew);

public sealed class TitleView
{
    public int Id { get; init; }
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

    /// <summary>The date that makes this title "new": when it was added, else its release date.</summary>
    public DateOnly? NewnessDate => NewSinceUtc is { } d ? DateOnly.FromDateTime(d) : ReleaseDate;

    public bool IsSeen => SeenAtUtc is not null;
    public bool IsNew => Providers.Any(p => p.IsNew);
}

public sealed class CatalogService(IDbContextFactory<AppDbContext> dbFactory, IOptionsMonitor<CatalogOptions> options)
{
    // Bayesian "weighted rating" (IMDb style) so a 9.5 with 3 votes doesn't beat an 8.4 with 20k votes.
    private const double MinVotesForRanking = 100;
    private const double MeanVote = 6.5;

    public async Task<List<TitleView>> QueryAsync(CatalogQuery q, CancellationToken ct = default)
    {
        var opt = options.CurrentValue;
        var now = DateTime.UtcNow;
        var staleCutoff = now.AddDays(-opt.StaleAfterDays);
        var newCutoff = now.AddDays(-opt.NewArrivalDays);
        var today = DateOnly.FromDateTime(now);
        var provider = string.IsNullOrEmpty(q.ProviderKey) ? null : q.ProviderKey;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var titles = db.Titles.AsNoTracking();

        // Availability filter (watchlist / seen show everything you marked, even if it left the service).
        if (q.View is not (CatalogView.Watchlist or CatalogView.Seen))
            titles = titles.Where(t => t.Availabilities.Any(a => a.LastSeenAtUtc >= staleCutoff && (provider == null || a.ProviderKey == provider)));
        else if (provider != null)
            titles = titles.Where(t => t.Availabilities.Any(a => a.ProviderKey == provider));

        if (q.MediaType is { } mt) titles = titles.Where(t => t.MediaType == mt);
        if (!string.IsNullOrEmpty(q.Genre))
        {
            // Movie and TV genres have different ids for the same name, so filter by name.
            var tokens = await db.Genres.Where(g => g.Name == q.Genre).Select(g => "," + g.Id + ",").Distinct().ToListAsync(ct);
            titles = titles.Where(t => tokens.Any(tok => t.GenreIds.Contains(tok)));
        }
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = $"%{q.Search.Trim()}%";
            titles = titles.Where(t => EF.Functions.Like(t.Name, pattern) || (t.OriginalName != null && EF.Functions.Like(t.OriginalName, pattern)));
        }
        if (q.HideObscure && q.View is not (CatalogView.Watchlist or CatalogView.Seen))
            titles = titles.Where(t => t.PosterPath != null && (t.VoteCount >= 5 || t.Popularity >= 8));
        if (q.HideSeen && q.View != CatalogView.Seen)
            titles = titles.Where(t => t.SeenAtUtc == null);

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
            NewSinceUtc = t.Availabilities
                .Where(a => !a.IsBaseline && a.FirstSeenAtUtc >= newCutoff && (provider == null || a.ProviderKey == provider))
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
            var candidates = await Project(titles.Where(t =>
                    t.Availabilities.Any(a => !a.IsBaseline && a.FirstSeenAtUtc >= newCutoff && (provider == null || a.ProviderKey == provider))
                    || (t.ReleaseDate != null && t.ReleaseDate <= today && t.ReleaseDate >= releasedFrom)))
                .ToListAsync(ct);
            return candidates
                .OrderByDescending(v => v.NewnessDate)
                .ThenByDescending(v => v.NewSinceUtc is not null)
                .ThenByDescending(v => v.Popularity)
                .Skip(q.Skip).Take(q.Take)
                .ToList();
        }

        titles = q.View switch
        {
            CatalogView.New => titles
                .Where(t => t.Availabilities.Any(a => !a.IsBaseline && a.FirstSeenAtUtc >= newCutoff && (provider == null || a.ProviderKey == provider)))
                .OrderByDescending(t => t.Availabilities
                    .Where(a => !a.IsBaseline && (provider == null || a.ProviderKey == provider))
                    .Max(a => a.FirstSeenAtUtc))
                .ThenByDescending(t => t.Popularity),

            CatalogView.Latest => titles
                .Where(t => t.ReleaseDate != null && t.ReleaseDate <= today && t.ReleaseDate >= today.AddDays(-opt.RecentReleaseDays))
                .OrderByDescending(t => t.ReleaseDate).ThenByDescending(t => t.Popularity),

            CatalogView.Airing => titles
                .Where(t => t.MediaType == MediaType.Tv && t.LastAiringSeenAtUtc >= now.AddDays(-3))
                .OrderByDescending(t => t.Popularity),

            CatalogView.Unseen => titles
                .Where(t => t.SeenAtUtc == null)
                .OrderByDescending(t => t.VoteCount / (t.VoteCount + MinVotesForRanking) * t.VoteAverage
                                        + MinVotesForRanking / (t.VoteCount + MinVotesForRanking) * MeanVote)
                .ThenByDescending(t => t.Popularity),

            CatalogView.Popular => titles.OrderByDescending(t => t.Popularity),

            CatalogView.Watchlist => titles.Where(t => t.OnWatchlist).OrderBy(t => t.SeenAtUtc != null).ThenByDescending(t => t.UpdatedAtUtc),

            CatalogView.Seen => titles.Where(t => t.SeenAtUtc != null)
                .OrderByDescending(t => t.MyRating).ThenByDescending(t => t.SeenAtUtc),

            _ => titles,
        };

        return await Project(titles.Skip(q.Skip).Take(q.Take)).ToListAsync(ct);
    }

    public async Task<Dictionary<(int, MediaType), string>> GetGenresAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Genres.AsNoTracking().ToDictionaryAsync(g => (g.Id, g.MediaType), g => g.Name, ct);
    }

    public async Task<List<string>> GetGenreNamesAsync(MediaType? type, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var q = db.Genres.AsNoTracking();
        if (type is { } t) q = q.Where(g => g.MediaType == t);
        return await q.Select(g => g.Name).Distinct().OrderBy(n => n).ToListAsync(ct);
    }

    public async Task SetWatchlistAsync(int titleId, bool on, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Titles.Where(t => t.Id == titleId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.OnWatchlist, on), ct);
    }

    /// <summary>Marks a title seen (now) or unseen. Unseen also clears your rating.</summary>
    public async Task<DateTime?> SetSeenAsync(int titleId, bool seen, CancellationToken ct = default)
    {
        DateTime? value = seen ? DateTime.UtcNow : null;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (seen)
            await db.Titles.Where(t => t.Id == titleId && t.SeenAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.SeenAtUtc, value), ct);
        else
            await db.Titles.Where(t => t.Id == titleId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.SeenAtUtc, (DateTime?)null).SetProperty(t => t.MyRating, (int?)null), ct);
        return value;
    }

    /// <summary>Sets your 1..10 rating (null clears it). Rating something also marks it seen.</summary>
    public async Task SetRatingAsync(int titleId, int? rating, CancellationToken ct = default)
    {
        if (rating is < 1 or > 10) throw new ArgumentOutOfRangeException(nameof(rating));
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var now = DateTime.UtcNow;
        await db.Titles.Where(t => t.Id == titleId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.MyRating, rating)
                .SetProperty(t => t.SeenAtUtc, t => rating != null && t.SeenAtUtc == null ? now : t.SeenAtUtc), ct);
    }

    public async Task<List<SyncRun>> GetRecentSyncRunsAsync(int take = 20, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.SyncRuns.AsNoTracking().OrderByDescending(r => r.StartedAtUtc).Take(take).ToListAsync(ct);
    }

    public async Task<(int Titles, int Seen, int Watchlist)> GetStatsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await db.Titles.CountAsync(ct),
                await db.Titles.CountAsync(t => t.SeenAtUtc != null, ct),
                await db.Titles.CountAsync(t => t.OnWatchlist, ct));
    }
}

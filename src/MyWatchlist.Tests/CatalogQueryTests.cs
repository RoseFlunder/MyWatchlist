namespace MyWatchlist.Tests;

/// <summary>What the lists show: service and genre filters, seen handling, What's new and new seasons.</summary>
public sealed class CatalogQueryTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly CatalogService _catalog;

    public CatalogQueryTests() => _catalog = TestCatalog.Service(_db);

    public void Dispose() => _db.Dispose();

    private async Task<List<string>> NamesAsync(CatalogQuery q) => (await _catalog.QueryAsync(q)).Select(v => v.Name).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public async Task Service_filter_keeps_titles_on_the_chosen_services()
    {
        _db.Add("On Prime", on: ["prime"]);
        _db.Add("On Netflix", on: ["netflix"]);
        _db.Add("On both", on: ["prime", "netflix"]);

        Assert.Equal(["On Prime", "On both"], await NamesAsync(new(CatalogView.Popular, ProviderKeys: ["prime"])));
        Assert.Equal(["On Netflix", "On Prime", "On both"], await NamesAsync(new(CatalogView.Popular)));
        Assert.Empty(await NamesAsync(new(CatalogView.Popular, ProviderKeys: [])));
    }

    [Fact]
    public async Task Watchlist_shows_titles_on_no_service_unless_a_service_is_chosen()
    {
        _db.Add("Saved from search", on: [], setup: t => t.OnWatchlist = true);
        _db.Add("On Prime", on: ["prime"], setup: t => t.OnWatchlist = true);

        Assert.Equal(["On Prime", "Saved from search"], await NamesAsync(new(CatalogView.Watchlist)));
        Assert.Equal(["On Prime"], await NamesAsync(new(CatalogView.Watchlist, ProviderKeys: ["prime"])));
    }

    [Fact]
    public async Task My_services_default_to_the_configured_ones_until_chosen()
    {
        Assert.Equal(["hbo", "prime"], (await _catalog.GetMyServicesAsync()).Order());

        await _catalog.SetMyServicesAsync(["netflix", "unknown-service"]);
        Assert.Equal(["netflix"], await _catalog.GetMyServicesAsync());
    }

    [Fact]
    public async Task Seen_titles_are_hidden_and_top_rated_never_shows_them()
    {
        _db.Add("Seen", setup: t => t.SeenAtUtc = DateTime.UtcNow);
        _db.Add("Not seen");

        Assert.Equal(["Not seen"], await NamesAsync(new(CatalogView.Popular, HideSeen: true)));
        Assert.Equal(["Not seen", "Seen"], await NamesAsync(new(CatalogView.Popular)));
        Assert.Equal(["Not seen"], await NamesAsync(new(CatalogView.Unseen)));
    }

    [Fact]
    public async Task Hidden_genres_leave_out_every_title_having_one()
    {
        await using (var db = _db.CreateDbContext())
        {
            db.Genres.AddRange(
                new Genre { Id = 16, MediaType = MediaType.Movie, Name = "Animation" },
                new Genre { Id = 16, MediaType = MediaType.Tv, Name = "Animation" },
                new Genre { Id = 35, MediaType = MediaType.Movie, Name = "Comedy" });
            await db.SaveChangesAsync();
        }
        _db.Add("Animated comedy", genreIds: ",16,35,");
        _db.Add("Animated series", MediaType.Tv, genreIds: ",16,");
        _db.Add("Comedy", genreIds: ",35,");

        Assert.Equal(["Comedy"], await NamesAsync(new(CatalogView.Popular, ExcludeGenres: ["Animation"])));
        Assert.Equal(["Animated comedy", "Comedy"], await NamesAsync(new(CatalogView.Popular, Genre: "Comedy")));
    }

    [Fact]
    public async Task Whats_new_has_new_arrivals_and_fresh_releases_but_not_old_catalog()
    {
        _db.Add("New on Prime", newOnService: true);
        _db.Add("Fresh release", setup: t => t.ReleaseDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)));
        _db.Add("Old catalog");

        Assert.Equal(["Fresh release", "New on Prime"], await NamesAsync(new(CatalogView.WhatsNew, HideSeen: true)));
    }

    [Fact]
    public async Task Seen_series_with_a_new_season_is_back_in_whats_new()
    {
        var seasonStart = DateTime.UtcNow.AddDays(-20);
        // Seen up to season 3, season 4 started 20 days ago.
        _db.Add("Behind", MediaType.Tv, setup: t => Seen(t, upTo: 3, latest: 4, seasonStart));
        // Caught up.
        _db.Add("Caught up", MediaType.Tv, setup: t => Seen(t, upTo: 4, latest: 4, seasonStart));
        // Marked seen as a whole before season 4 started: counts as behind.
        _db.Add("Seen before season 4", MediaType.Tv, setup: t => Seen(t, upTo: null, latest: 4, seasonStart, seenAt: seasonStart.AddDays(-60)));
        // Marked seen as a whole after season 4 started: caught up.
        _db.Add("Seen after season 4", MediaType.Tv, setup: t => Seen(t, upTo: null, latest: 4, seasonStart, seenAt: seasonStart.AddDays(5)));
        // New season, but it started long ago: not "new" any more.
        _db.Add("Old new season", MediaType.Tv, setup: t => Seen(t, upTo: 1, latest: 2, DateTime.UtcNow.AddDays(-200)));

        var views = await _catalog.QueryAsync(new(CatalogView.WhatsNew, HideSeen: true));
        Assert.Equal(["Behind", "Seen before season 4"], views.Select(v => v.Name).Order());
        Assert.All(views, v => Assert.Equal(4, v.NewSeason));

        // Elsewhere they stay seen.
        Assert.Empty(await NamesAsync(new(CatalogView.Popular, HideSeen: true)));
    }

    [Fact]
    public async Task Marking_seen_seasons_and_unmarking_seen()
    {
        var t = _db.Add("Shogun", MediaType.Tv);

        var seenAt = await _catalog.SetSeenSeasonsAsync(t.Id, 2);
        Assert.NotNull(seenAt);
        Assert.Equal(2, _db.Get(t.Id).SeenSeasons);

        await _catalog.SetSeenAsync(t.Id, false);
        var after = _db.Get(t.Id);
        Assert.Null(after.SeenAtUtc);
        Assert.Null(after.SeenSeasons);
    }

    /// <summary>The database rule and the one on <see cref="TitleView"/> must agree.</summary>
    [Theory]
    [InlineData(null, false, null, false)] // not seen
    [InlineData(3, true, null, true)]       // seen up to 3 of 4
    [InlineData(4, true, null, false)]      // caught up
    [InlineData(null, true, -60, true)]     // seen as a whole before season 4 started
    [InlineData(null, true, 5, false)]      // ... after it started
    public void New_season_rule_is_the_same_in_database_and_view(int? upTo, bool seen, int? seenDaysAfterStart, bool expected)
    {
        var start = DateTime.UtcNow.AddDays(-20);
        var seenAt = seen ? start.AddDays(seenDaysAfterStart ?? 10) : (DateTime?)null;
        var title = new Title { MediaType = MediaType.Tv, SeenAtUtc = seenAt, SeenSeasons = upTo, LatestSeason = 4, LatestSeasonStartUtc = start };
        var view = new TitleView { MediaType = MediaType.Tv, SeenAtUtc = seenAt, SeenSeasons = upTo, LatestSeason = 4, LatestSeasonStartUtc = start };

        Assert.Equal(expected, TitleRules.HasUnseenNewSeason.Compile()(title));
        Assert.Equal(expected, view.NewSeason is not null);
    }

    private static void Seen(Title t, int? upTo, int latest, DateTime seasonStart, DateTime? seenAt = null)
    {
        t.SeenAtUtc = seenAt ?? DateTime.UtcNow;
        t.SeenSeasons = upTo;
        t.LatestSeason = latest;
        t.LatestSeasonStartUtc = seasonStart;
    }
}

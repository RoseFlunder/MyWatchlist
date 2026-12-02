using Microsoft.EntityFrameworkCore;

namespace MyWatchlist.Tests;

/// <summary>Taking over the server's catalog on the phone, and the change announcements (incl. the long poll).</summary>
public sealed class CatalogImportAndFeedTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private static TitleSnapshot Snapshot(int tmdbId, string name) =>
        new(tmdbId, MediaType.Tv, name, null, "en", null, null, null, null, 8, 500, 20, ",18,");

    private async Task ImportAsync(params CatalogTitle[] titles)
    {
        await using var db = _db.CreateDbContext();
        await CatalogImport.ApplyPageAsync(db, new CatalogSyncResponse(titles.ToList(), [], DateTime.UtcNow, 0, false), default);
    }

    [Fact]
    public async Task Import_takes_over_titles_availability_and_seasons()
    {
        var first = new DateTime(2026, 1, 1);
        await ImportAsync(new CatalogTitle(Snapshot(7, "The Bear"), null,
            [new AvailabilityDto("hbo", first, first.AddDays(30), IsBaseline: false)], LatestSeason: 3, LatestSeasonStartUtc: first));

        await using var db = _db.CreateDbContext();
        var t = await db.Titles.Include(x => x.Availabilities).SingleAsync();
        Assert.Equal("The Bear", t.Name);
        Assert.Equal(3, t.LatestSeason);
        var av = Assert.Single(t.Availabilities);
        Assert.Equal(("hbo", first, false), (av.ProviderKey, av.FirstSeenAtUtc, av.IsBaseline));
    }

    [Fact]
    public async Task Import_from_an_older_server_keeps_known_season_data()
    {
        var t = _db.Add("Slow Horses", MediaType.Tv, setup: x => { x.LatestSeason = 5; x.LatestSeasonStartUtc = DateTime.UtcNow; });

        await ImportAsync(new CatalogTitle(Snapshot(t.TmdbId, "Slow Horses"), null, [])); // no season fields

        Assert.Equal(5, _db.Get(t.Id).LatestSeason);
    }

    [Fact]
    public async Task Import_keeps_the_later_last_seen_date()
    {
        var t = _db.Add("Fallout", MediaType.Tv, on: ["prime"]);
        var old = DateTime.UtcNow.AddDays(-100);

        await ImportAsync(new CatalogTitle(Snapshot(t.TmdbId, "Fallout"), null, [new AvailabilityDto("prime", old, old, true)]));

        await using var db = _db.CreateDbContext();
        var av = await db.Availabilities.SingleAsync();
        Assert.True(av.LastSeenAtUtc > old); // the phone's own newer sighting stays
        Assert.Equal(old, av.FirstSeenAtUtc); // the server's "first seen" wins
    }

    [Fact]
    public async Task Long_poll_answers_at_once_on_a_new_version_and_waits_otherwise()
    {
        var changes = new DataChanges();

        Assert.Equal(0, await changes.WaitAsync(-1, TimeSpan.FromSeconds(5), default)); // unknown version: immediately

        var waiting = changes.WaitAsync(0, TimeSpan.FromSeconds(5), default);
        Assert.False(waiting.IsCompleted);
        changes.Notify(DataChangeKind.Catalog, byUser: false);
        Assert.Equal(1, await waiting.WaitAsync(TimeSpan.FromSeconds(2)));

        Assert.Equal(1, await changes.WaitAsync(1, TimeSpan.FromMilliseconds(50), default)); // nothing new: after the timeout
    }

    [Fact]
    public async Task Own_edits_are_announced_as_made_by_the_user()
    {
        using var db = new TestDb();
        var t = db.Add("Past Lives");
        var changes = new DataChanges();
        var announced = new List<DataChange>();
        changes.Changed += announced.Add;
        var catalog = TestCatalog.Service(db, changes);

        await catalog.SetWatchlistAsync(t.Id, true);
        await catalog.SetMyServicesAsync(["netflix"]);

        Assert.Equal([new DataChange(DataChangeKind.Personal, true), new DataChange(DataChangeKind.Personal, true)], announced);
    }
}

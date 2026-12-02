using Microsoft.Extensions.Logging.Abstractions;

namespace MyWatchlist.Tests;

/// <summary>Merging watchlist / seen / ratings / settings between devices: "newest wins".</summary>
public sealed class PersonalSyncTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private static PersonalChange Change(Title t, DateTime updated, bool watchlist = false, DateTime? seen = null,
        int? rating = null, int? seenSeasons = null, TitleSnapshot? snapshot = null) =>
        new(t.TmdbId, t.MediaType, watchlist, seen, rating, updated, snapshot, seenSeasons);

    private async Task<(int Applied, int Ignored)> ApplyAsync(params PersonalChange[] changes)
    {
        await using var db = _db.CreateDbContext();
        return await HomeSyncService.ApplyPersonalChangesAsync(db, changes, CancellationToken.None);
    }

    [Fact]
    public async Task Newer_change_wins_and_older_one_is_ignored()
    {
        var t = _db.Add("Dune", setup: x => { x.OnWatchlist = true; x.PersonalUpdatedAtUtc = new DateTime(2026, 6, 1); });

        var older = await ApplyAsync(Change(t, new DateTime(2026, 5, 1), watchlist: false));
        Assert.Equal((0, 1), older);
        Assert.True(_db.Get(t.Id).OnWatchlist);

        var newer = await ApplyAsync(Change(t, new DateTime(2026, 7, 1), watchlist: false, rating: 8, seen: new DateTime(2026, 7, 1)));
        Assert.Equal((1, 0), newer);
        var after = _db.Get(t.Id);
        Assert.False(after.OnWatchlist);
        Assert.Equal(8, after.MyRating);
        Assert.True(after.PersonalSeq > 0);
    }

    [Fact]
    public async Task Unknown_title_is_created_from_its_snapshot_and_ignored_without_one()
    {
        var snapshot = new TitleSnapshot(42, MediaType.Tv, "Severance", null, "en", null, null, null, null, 8.4, 2000, 50, ",18,");
        var withSnapshot = new PersonalChange(42, MediaType.Tv, true, null, null, DateTime.UtcNow, snapshot);
        var without = new PersonalChange(43, MediaType.Tv, true, null, null, DateTime.UtcNow, null);

        Assert.Equal((1, 1), await ApplyAsync(withSnapshot, without));

        await using var db = _db.CreateDbContext();
        var created = db.Titles.Single();
        Assert.Equal("Severance", created.Name);
        Assert.True(created.OnWatchlist);
    }

    [Fact]
    public async Task Rating_out_of_range_is_ignored()
    {
        var t = _db.Add("Heat");
        Assert.Equal((0, 1), await ApplyAsync(Change(t, DateTime.UtcNow, rating: 11)));
        Assert.Null(_db.Get(t.Id).MyRating);
    }

    [Fact]
    public async Task Seen_seasons_are_synced_both_ways()
    {
        var t = _db.Add("Andor", MediaType.Tv);
        await ApplyAsync(Change(t, DateTime.UtcNow, seen: DateTime.UtcNow, seenSeasons: 1));

        var stored = _db.Get(t.Id);
        Assert.Equal(1, stored.SeenSeasons);
        Assert.Equal(1, HomeSyncService.ToPersonalChange(stored).SeenSeasons);
    }

    [Fact]
    public async Task Server_returns_changes_after_the_cursor_and_signals_the_change()
    {
        var status = new SyncStatus();
        var service = new HomeSyncService(_db, status, NullLogger<HomeSyncService>.Instance);
        var before = _db.Add("Before", setup: x => { x.OnWatchlist = true; x.PersonalUpdatedAtUtc = DateTime.UtcNow; x.PersonalSeq = 100; });
        var after = _db.Add("After", setup: x => { x.OnWatchlist = true; x.PersonalUpdatedAtUtc = DateTime.UtcNow; x.PersonalSeq = 300; });
        var incoming = _db.Add("Incoming");

        var res = await service.SyncPersonalAsync(new PersonalSyncRequest(200, [Change(incoming, DateTime.UtcNow, watchlist: true)],
            [new SettingChange(CatalogService.MyServicesSetting, "prime", DateTime.UtcNow)]), CancellationToken.None);

        Assert.Equal(2, res.Applied); // the title and the setting
        Assert.Contains(res.Changes, c => c.TmdbId == after.TmdbId);
        Assert.Contains(res.Changes, c => c.TmdbId == incoming.TmdbId); // now changed on the server, too
        Assert.DoesNotContain(res.Changes, c => c.TmdbId == before.TmdbId);
        Assert.Contains(res.Settings!, s => s is { Key: CatalogService.MyServicesSetting, Value: "prime" });
        Assert.Equal(1, status.DataVersion);
    }

    [Fact]
    public async Task Older_setting_does_not_overwrite_a_newer_one()
    {
        await using var db = _db.CreateDbContext();
        var key = CatalogService.MyServicesSetting;
        Assert.Equal(1, await HomeSyncService.ApplySettingChangesAsync(db, [new SettingChange(key, "prime,hbo", new DateTime(2026, 6, 1))], default));
        Assert.Equal(0, await HomeSyncService.ApplySettingChangesAsync(db, [new SettingChange(key, "netflix", new DateTime(2026, 5, 1))], default));

        Assert.Equal(["hbo", "prime"], (await TestCatalog.Service(_db).GetMyServicesAsync()).Order());
    }
}

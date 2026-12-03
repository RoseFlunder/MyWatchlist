using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace MyWatchlist.Tests;

/// <summary>
/// Two phones and the home server, each with its own database, synced through the same code the app uses
/// (<see cref="PersonalSyncClient"/>); requests and answers go through JSON like over the network.
/// </summary>
public sealed class SyncClientTests : IDisposable
{
    private readonly TestDb _serverDb = new();
    private readonly HomeSyncService _server;
    private readonly Phone _a, _b;

    public SyncClientTests()
    {
        _server = new HomeSyncService(_serverDb, new DataChanges(), NullLogger<HomeSyncService>.Instance);
        _a = new Phone(this);
        _b = new Phone(this);
    }

    public void Dispose()
    {
        _a.Db.Dispose();
        _b.Db.Dispose();
        _serverDb.Dispose();
    }

    private sealed class Phone(SyncClientTests test)
    {
        public TestDb Db { get; } = new();
        public PersonalSyncState State { get; } = new();
        public CatalogService Catalog => TestCatalog.Service(Db);

        public async Task<PersonalSyncResult> SyncAsync(HomeSyncService? server = null)
        {
            var target = server ?? test._server;
            await using var db = Db.CreateDbContext();
            return await PersonalSyncClient.SyncAsync(db, State, await target.GetPersonalSeqMaxAsync(), async (request, ct) =>
                Wire(await target.SyncPersonalAsync(Wire(request), ct)), default);
        }

        public async Task<Title?> FindAsync(int tmdbId)
        {
            await using var db = Db.CreateDbContext();
            return await db.Titles.AsNoTracking().SingleOrDefaultAsync(t => t.TmdbId == tmdbId);
        }
    }

    private static T Wire<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, SyncJson.Options), SyncJson.Options)!;

    [Fact]
    public async Task A_change_on_one_phone_reaches_the_other()
    {
        var dune = _a.Db.Add("Dune");
        await _a.Catalog.SetWatchlistAsync(dune.Id, true);

        Assert.Equal(1, (await _a.SyncAsync()).Sent);
        Assert.Equal(1, (await _b.SyncAsync()).Received);

        var onB = await _b.FindAsync(dune.TmdbId); // created on B from the snapshot
        Assert.NotNull(onB);
        Assert.Equal("Dune", onB.Name);
        Assert.True(onB.OnWatchlist);
    }

    [Fact]
    public async Task Received_changes_are_not_sent_back()
    {
        var dune = _a.Db.Add("Dune");
        await _a.Catalog.SetWatchlistAsync(dune.Id, true);
        await _a.SyncAsync();
        await _b.SyncAsync();

        Assert.Equal(0, (await _b.SyncAsync()).Sent);
        Assert.Equal(0, (await _a.SyncAsync()).Sent);
    }

    [Fact]
    public async Task Different_changes_on_both_phones_before_syncing_both_survive()
    {
        var dune = _a.Db.Add("Dune");
        await _a.Catalog.SetSeenAsync(dune.Id, true);
        await _a.SyncAsync();
        await _b.SyncAsync();
        var onB = (await _b.FindAsync(dune.TmdbId))!;

        await _a.Catalog.SetRatingAsync(dune.Id, 9);         // phone A rates …
        await Task.Delay(5);
        await _b.Catalog.SetWatchlistAsync(onB.Id, true);      // … phone B adds to the watchlist, neither synced yet
        await _a.SyncAsync();
        await _b.SyncAsync();
        await _a.SyncAsync();

        foreach (var phone in new[] { _a, _b })
        {
            var t = (await phone.FindAsync(dune.TmdbId))!;
            Assert.Equal(9, t.MyRating);
            Assert.True(t.OnWatchlist);
            Assert.NotNull(t.SeenAtUtc);
        }
    }

    [Fact]
    public async Task Shared_settings_reach_the_other_phone()
    {
        await _a.Catalog.SetMyServicesAsync(["netflix", "prime"]);
        await _a.SyncAsync();
        await _b.SyncAsync();

        Assert.Equal(["netflix", "prime"], (await _b.Catalog.GetMyServicesAsync()).Order());
    }

    [Fact]
    public async Task After_a_server_restore_the_phone_sends_everything_again()
    {
        var dune = _a.Db.Add("Dune");
        var heat = _a.Db.Add("Heat");
        await _a.Catalog.SetWatchlistAsync(dune.Id, true);
        await _a.Catalog.SetRatingAsync(heat.Id, 8);
        await _a.SyncAsync();
        Assert.Equal(0, (await _a.SyncAsync()).Sent); // nothing new

        // The server is restored to an empty backup (before any of this).
        using var restoredDb = new TestDb();
        var restored = new HomeSyncService(restoredDb, new DataChanges(), NullLogger<HomeSyncService>.Instance);

        var result = await _a.SyncAsync(restored);
        Assert.True(result.ServerWasRestored);
        Assert.Equal(2, result.Sent);

        await using var db = restoredDb.CreateDbContext();
        Assert.True((await db.Titles.SingleAsync(t => t.TmdbId == dune.TmdbId)).OnWatchlist);
        Assert.Equal(8, (await db.Titles.SingleAsync(t => t.TmdbId == heat.TmdbId)).MyRating);
    }

    [Fact]
    public void Protocol_mismatch_says_which_side_to_update()
    {
        Assert.Null(PersonalSyncClient.ProtocolProblem(SyncProtocol.Version));
        Assert.Contains("the home server is out of date", PersonalSyncClient.ProtocolProblem(SyncProtocol.Version - 1));
        Assert.Contains("this app is out of date", PersonalSyncClient.ProtocolProblem(SyncProtocol.Version + 1));
    }

    [Theory]
    [InlineData(1, 15)]
    [InlineData(2, 30)]
    [InlineData(3, 60)]
    [InlineData(5, 240)]
    [InlineData(6, 300)]  // capped at 5 minutes
    [InlineData(50, 300)]
    public void Waiting_for_changes_retries_less_often_after_failures(int failures, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), PersonalSyncClient.WatchRetryDelay(failures));
}

/// <summary>Where the phone's back button leads once nothing is open on top.</summary>
public sealed class BackNavigationTests
{
    [Theory]
    [InlineData("", null)]               // Discover: leave the app
    [InlineData("?view=top", null)]      // Discover → Top rated is still Discover
    [InlineData("watchlist", "/")]
    [InlineData("seen", "/")]
    [InlineData("search", "/")]
    [InlineData("status", "/")]
    [InlineData("settings", "/status")]  // sub-page: back to its tab
    [InlineData("Settings/", "/status")]
    [InlineData("unknown-page", "/")]
    public void Back_target(string url, string? expected) => Assert.Equal(expected, BackNavigation.TargetFor(url));
}

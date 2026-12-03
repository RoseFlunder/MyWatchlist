using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using MyWatchlist.Data;
using MyWatchlist.Services;
using MyWatchlist.Sync;

namespace MyWatchlist.App;

/// <summary>Observable state of the home sync, shown on the Status page.</summary>
public sealed class HomeSyncState
{
    public bool IsRunning { get; private set; }
    public string? Message { get; private set; }
    /// <summary>True/false after the last attempt reached / didn't reach the server; null = not tried yet.</summary>
    public bool? Reachable { get; private set; }

    public event Action? Changed;

    public void Set(bool? running = null, string? message = null, bool? reachable = null)
    {
        if (running is not null) IsRunning = running.Value;
        if (message is not null) Message = message;
        if (reachable is not null) Reachable = reachable;
        Changed?.Invoke();
    }
}

/// <summary>
/// Syncs with the home server whenever it is reachable (i.e. at home):
/// pushes local watchlist/seen/rating changes, pulls the server's, takes over the server's catalog,
/// and adopts the TMDB key if the app has none yet. Away from home it simply fails quietly.
/// </summary>
public sealed class HomeSyncClient(
    IHttpClientFactory httpFactory,
    IDbContextFactory<AppDbContext> dbFactory,
    AppSettings settings,
    DataChanges changes,
    ILogger<HomeSyncClient> logger)
{
    public const string HttpClientName = "home";
    private static readonly TimeSpan ReachabilityTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Readable error text. Release builds on Android strip .NET's built-in exception messages,
    /// so we describe the common network problems ourselves.
    /// </summary>
    public static string Describe(Exception ex) => ex switch
    {
        LocalNetworkDeniedException => "the app may not access your local network. Allow it in Android settings → Apps → Watchlist → Permissions → Nearby devices",
        TaskCanceledException or OperationCanceledException => $"no answer within {ReachabilityTimeout.TotalSeconds:0} seconds",
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.UpgradeRequired } => "the app and the home server have different versions – update both",
        HttpRequestException { StatusCode: { } code } => $"server answered {(int)code} {code}",
        HttpRequestException h when h.InnerException is { } inner => $"connection failed ({inner.GetType().Name}: {inner.Message})",
        _ => $"{ex.GetType().Name}: {ex.Message}",
    };
    private static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(2);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Timer? _debounce;
    private volatile bool _syncAgain;
    private CancellationTokenSource? _watchCts;

    // Long poll of the server's change version (GET api/sync/changes), while the app is open.
    private static readonly TimeSpan WatchRequestTimeout = TimeSpan.FromSeconds(55); // server answers after 45 s
    private static readonly TimeSpan WatchRetryMin = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan WatchRetryMax = TimeSpan.FromMinutes(5);

    public HomeSyncState State { get; } = new();

    /// <summary>Hook up the automatic triggers (own changes, Wi-Fi changes).</summary>
    public void Start()
    {
        // Own edits go home soon (changes that came in by a sync don't need to go back).
        changes.Changed += c =>
        {
            if (c is { Kind: DataChangeKind.Personal, ByUser: true }) SyncSoon(TimeSpan.FromSeconds(2), personalOnly: true);
        };
        Connectivity.Current.ConnectivityChanged += (_, e) =>
        {
            if (e.NetworkAccess == NetworkAccess.Internet && e.ConnectionProfiles.Contains(ConnectionProfile.WiFi))
                SyncSoon(TimeSpan.FromSeconds(3));
        };
    }

    /// <summary>On app start / resume: sync unless that happened very recently.</summary>
    public void SyncIfDue()
    {
        if (settings.LastHomeSyncUtc is { } last && DateTime.UtcNow - last < MinInterval) return;
        SyncSoon(TimeSpan.Zero);
    }

    /// <summary>
    /// While the app is in the foreground: wait for changes on the home server (long poll) and sync
    /// as soon as there are some – e.g. the other phone just added something to the watchlist.
    /// </summary>
    public void StartWatching()
    {
        if (_watchCts is not null) return;
        _watchCts = new CancellationTokenSource();
        var ct = _watchCts.Token;
        _ = Task.Run(() => WatchAsync(ct));
    }

    public void StopWatching()
    {
        _watchCts?.Cancel();
        _watchCts?.Dispose();
        _watchCts = null;
    }

    private async Task WatchAsync(CancellationToken ct)
    {
        long? known = null;
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var serverUrl = settings.ServerUrl;
                if (string.IsNullOrEmpty(serverUrl) || !await LocalNetworkPermission.IsGrantedAsync())
                {
                    await Task.Delay(TimeSpan.FromMinutes(1), ct);
                    continue;
                }

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(WatchRequestTimeout);
                using var req = CreateRequest(HttpMethod.Get, serverUrl, settings.SyncToken, $"api/sync/changes?known={known ?? -1}");
                using var res = await Http.SendAsync(req, cts.Token);
                res.EnsureSuccessStatusCode();
                var version = (await res.Content.ReadFromJsonAsync<SyncChanges>(SyncJson.Options, cts.Token))!.Version;

                // The first answer only tells the current version; after that a new one means "something changed".
                if (known is not null && version != known)
                {
                    logger.LogInformation("Home server has changes, syncing");
                    SyncSoon(TimeSpan.Zero, personalOnly: true);
                }
                known = version;
                failures = 0;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Not at home, server down or too old for this endpoint: try again later, less often each time.
                failures++;
                var wait = TimeSpan.FromTicks(Math.Min(WatchRetryMax.Ticks, WatchRetryMin.Ticks << Math.Min(failures - 1, 5)));
                logger.LogDebug("Watching home server failed ({Message}), retry in {Wait}", Describe(ex), wait);
                try { await Task.Delay(wait, ct); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    public void SyncSoon(TimeSpan delay, bool personalOnly = false)
    {
        if (string.IsNullOrEmpty(settings.ServerUrl)) return;
        _debounce?.Dispose();
        _debounce = new Timer(_ => _ = SyncAsync(personalOnly), null, delay, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Checks the server and returns its info (used by "Test connection" in the settings).</summary>
    public Task<SyncInfo> GetInfoAsync(string serverUrl, string token, CancellationToken ct = default) =>
        // Off the UI thread: Android's HTTP stack must not be driven from the main (Blazor) thread.
        Task.Run(async () =>
        {
            // Android 17+: without the local network permission, connections to the home server just hang.
            if (!await LocalNetworkPermission.EnsureAsync()) throw new LocalNetworkDeniedException();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ReachabilityTimeout);
            using var req = CreateRequest(HttpMethod.Get, serverUrl, token, "api/sync/info");
            using var res = await Http.SendAsync(req, cts.Token);
            res.EnsureSuccessStatusCode();
            return (await res.Content.ReadFromJsonAsync<SyncInfo>(SyncJson.Options, cts.Token))!;
        }, ct);

    public async Task<bool> SyncAsync(bool personalOnly = false, CancellationToken ct = default)
    {
        var serverUrl = settings.ServerUrl;
        if (string.IsNullOrEmpty(serverUrl))
        {
            State.Set(message: "No home server set up (Settings).");
            return false;
        }
        if (!await _gate.WaitAsync(0, ct))
        {
            // A sync is running already: run another one afterwards, so changes that came in meanwhile aren't missed.
            _syncAgain = true;
            return false;
        }

        try
        {
            State.Set(running: true, message: "Connecting to home server…");

            SyncInfo info;
            try
            {
                info = await GetInfoAsync(serverUrl, settings.SyncToken, ct);
            }
            catch (LocalNetworkDeniedException ex)
            {
                State.Set(running: false, reachable: false, message: $"Can't sync: {Describe(ex)}.");
                return false;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
            {
                logger.LogInformation("Home server not reachable: {Message}", Describe(ex));
                State.Set(running: false, reachable: false, message: $"Home server not reachable ({Describe(ex)}) – probably not at home. Your changes are kept and synced later.");
                return false;
            }

            // Different data format: syncing would reset fields one side doesn't know – stop until both are updated.
            if (info.ProtocolVersion != SyncProtocol.Version)
            {
                var update = info.ProtocolVersion < SyncProtocol.Version ? "the home server" : "this app";
                State.Set(running: false, reachable: true,
                    message: $"Not synced: {update} is out of date (sync version {info.ProtocolVersion} vs. {SyncProtocol.Version}). Update {update} – your changes are kept.");
                return false;
            }

            // First contact: take over the TMDB key and region/language, so nothing has to be typed on the phone.
            if (string.IsNullOrEmpty(settings.TmdbApiKey) && !string.IsNullOrEmpty(info.TmdbApiKey))
            {
                settings.TmdbApiKey = info.TmdbApiKey;
                settings.Region = info.Region;
                settings.Language = info.Language;
            }

            State.Set(message: "Syncing watchlist and ratings…", reachable: true);
            // Server restored from a backup: what this phone already sent may be missing there – send everything again.
            if (HomeSyncService.ServerWentBack(settings.ServerSeqMax, info.PersonalSeqMax))
            {
                logger.LogWarning("Home server data is older than at the last sync (restored from a backup?) – sending all personal data again");
                settings.PushedSeq = 0;
                settings.PersonalCursor = 0;
            }

            var (sent, received) = await SyncPersonalAsync(serverUrl, ct);

            var catalogTitles = 0;
            if (!personalOnly)
            {
                State.Set(message: "Loading catalog from home server…");
                catalogTitles = await PullCatalogAsync(serverUrl, ct);
                settings.LastHomeCatalogUtc = DateTime.UtcNow;
            }

            settings.LastHomeSyncUtc = DateTime.UtcNow;

            // Let the lists and the Status page show what came in.
            if (received > 0) changes.Notify(DataChangeKind.Personal, byUser: false);
            if (catalogTitles > 0) changes.Notify(DataChangeKind.Catalog, byUser: false);

            var summary = $"Synced with {info.Server}: {sent} sent, {received} received" + (personalOnly ? "." : $", {catalogTitles} catalog updates.");
            State.Set(running: false, message: summary);
            logger.LogInformation("{Summary}", summary);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Home sync failed");
            State.Set(running: false, message: "Home sync failed: " + Describe(ex));
            return false;
        }
        finally
        {
            _gate.Release();
            if (_syncAgain)
            {
                _syncAgain = false;
                SyncSoon(TimeSpan.FromSeconds(1), personalOnly: true);
            }
        }
    }

    private async Task<(int Sent, int Received)> SyncPersonalAsync(string serverUrl, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        // Everything changed locally since the last successful push.
        var pushedSeq = settings.PushedSeq;
        var dirty = await db.Titles.AsNoTracking()
            .Where(t => t.PersonalSeq > pushedSeq && t.PersonalUpdatedAtUtc != null)
            .ToListAsync(ct);
        var dirtySettings = await db.SharedSettings.AsNoTracking().Where(s => s.Seq > pushedSeq).ToListAsync(ct);

        using var req = CreateRequest(HttpMethod.Post, serverUrl, settings.SyncToken, "api/sync/personal");
        req.Content = JsonContent.Create(new PersonalSyncRequest(settings.PersonalCursor,
            dirty.Select(HomeSyncService.ToPersonalChange).ToList(),
            dirtySettings.Select(s => new SettingChange(s.Key, s.Value, s.UpdatedAtUtc)).ToList()), options: SyncJson.Options);
        using var res = await Http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        var response = (await res.Content.ReadFromJsonAsync<PersonalSyncResponse>(SyncJson.Options, ct))!;

        // Server changes win where they are newer (same rule as on the server).
        var (applied, _) = await HomeSyncService.ApplyPersonalChangesAsync(db, response.Changes, ct);
        applied += await HomeSyncService.ApplySettingChangesAsync(db, response.Settings ?? [], ct);

        var pushed = dirty.Select(t => t.PersonalSeq).Concat(dirtySettings.Select(s => s.Seq)).DefaultIfEmpty(pushedSeq).Max();
        settings.PushedSeq = Math.Max(pushedSeq, pushed);
        settings.PersonalCursor = response.Cursor;
        if (response.PersonalSeqMax is { } seqMax) settings.ServerSeqMax = seqMax;
        return (dirty.Count + dirtySettings.Count, applied);
    }

    private async Task<int> PullCatalogAsync(string serverUrl, CancellationToken ct)
    {
        var total = 0;
        while (true)
        {
            // Send the cursor without time zone suffix: the server compares it with its stored (UTC) values as-is.
            var since = settings.CatalogSince;
            var query = $"api/sync/catalog?take=1000&afterId={settings.CatalogAfterId}"
                + (since == DateTime.MinValue ? "" : $"&since={Uri.EscapeDataString(since.ToString("yyyy-MM-ddTHH:mm:ss.fffffff"))}");

            using var req = CreateRequest(HttpMethod.Get, serverUrl, settings.SyncToken, query);
            using var res = await Http.SendAsync(req, ct);
            res.EnsureSuccessStatusCode();
            var page = (await res.Content.ReadFromJsonAsync<CatalogSyncResponse>(SyncJson.Options, ct))!;

            await using (var db = await dbFactory.CreateDbContextAsync(ct))
                total += await CatalogImport.ApplyPageAsync(db, page, ct);

            settings.CatalogSince = DateTime.SpecifyKind(page.NextSince, DateTimeKind.Utc);
            settings.CatalogAfterId = page.NextAfterId;
            if (!page.HasMore) return total;
            State.Set(message: $"Loading catalog from home server… {total} titles");
        }
    }

    private HttpClient Http => httpFactory.CreateClient(HttpClientName);

    private static HttpRequestMessage CreateRequest(HttpMethod method, string serverUrl, string token, string path)
    {
        var req = new HttpRequestMessage(method, new Uri(new Uri(AppSettings.NormalizeServerUrl(serverUrl)), path));
        if (!string.IsNullOrEmpty(token)) req.Headers.Add("X-Sync-Token", token);
        req.Headers.Add(SyncProtocol.Header, SyncProtocol.Version.ToString());
        return req;
    }
}

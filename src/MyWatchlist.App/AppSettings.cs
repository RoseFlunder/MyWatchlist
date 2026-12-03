using Microsoft.Extensions.Options;

namespace MyWatchlist.App;

/// <summary>User settings of the app, stored in Android's preferences (survive app updates).</summary>
public sealed class AppSettings
{
    private const string KeyTmdbApiKey = "tmdb.apiKey";
    private const string KeyRegion = "tmdb.region";
    private const string KeyLanguage = "tmdb.language";

    public string TmdbApiKey
    {
        get => Preferences.Default.Get(KeyTmdbApiKey, "");
        set => Preferences.Default.Set(KeyTmdbApiKey, value?.Trim() ?? "");
    }

    public string Region
    {
        get => Preferences.Default.Get(KeyRegion, "DE");
        set => Preferences.Default.Set(KeyRegion, string.IsNullOrWhiteSpace(value) ? "DE" : value.Trim().ToUpperInvariant());
    }

    public string Language
    {
        get => Preferences.Default.Get(KeyLanguage, "en-US");
        set => Preferences.Default.Set(KeyLanguage, string.IsNullOrWhiteSpace(value) ? "en-US" : value.Trim());
    }

    // --- home server ---

    /// <summary>The Raspberry Pi at home (hostname "raspi", http port 5000).</summary>
    public const string DefaultServerUrl = "http://raspi.local:5000/";

    /// <summary>Home server address. Defaults to the Pi; an explicitly cleared field (empty) = no home sync.</summary>
    public string ServerUrl
    {
        get => Preferences.Default.Get("home.serverUrl", DefaultServerUrl);
        set => Preferences.Default.Set("home.serverUrl", NormalizeServerUrl(value));
    }

    /// <summary>Optional shared secret (server setting SyncApi:Token).</summary>
    public string SyncToken
    {
        get => Preferences.Default.Get("home.token", "");
        set => Preferences.Default.Set("home.token", value?.Trim() ?? "");
    }

    /// <summary>Server cursor for personal data ("give me what changed after this").</summary>
    public long PersonalCursor
    {
        get => Preferences.Default.Get("home.personalCursor", 0L);
        set => Preferences.Default.Set("home.personalCursor", value);
    }

    /// <summary>Local change marker up to which personal changes have been sent home.</summary>
    public long PushedSeq
    {
        get => Preferences.Default.Get("home.pushedSeq", 0L);
        set => Preferences.Default.Set("home.pushedSeq", value);
    }

    /// <summary>The server's newest personal change marker after the last sync (to notice a restored server).</summary>
    public long ServerSeqMax
    {
        get => Preferences.Default.Get("home.serverSeqMax", 0L);
        set => Preferences.Default.Set("home.serverSeqMax", value);
    }

    /// <summary>Server cursor for the catalog (time + id of the last title received).</summary>
    public DateTime CatalogSince
    {
        get => new(Preferences.Default.Get("home.catalogSinceTicks", DateTime.MinValue.Ticks), DateTimeKind.Utc);
        set => Preferences.Default.Set("home.catalogSinceTicks", value.Ticks);
    }

    public int CatalogAfterId
    {
        get => Preferences.Default.Get("home.catalogAfterId", 0);
        set => Preferences.Default.Set("home.catalogAfterId", value);
    }

    public DateTime? LastHomeSyncUtc
    {
        get => Preferences.Default.Get("home.lastSyncTicks", 0L) is var t and > 0 ? new DateTime(t, DateTimeKind.Utc) : null;
        set => Preferences.Default.Set("home.lastSyncTicks", value?.Ticks ?? 0L);
    }

    /// <summary>Last time the catalog was taken over from the home server (then no own TMDB refresh is needed).</summary>
    public DateTime? LastHomeCatalogUtc
    {
        get => Preferences.Default.Get("home.lastCatalogTicks", 0L) is var t and > 0 ? new DateTime(t, DateTimeKind.Utc) : null;
        set => Preferences.Default.Set("home.lastCatalogTicks", value?.Ticks ?? 0L);
    }

    /// <summary>Forget all sync progress (e.g. after switching to another server).</summary>
    public void ResetHomeSync()
    {
        PersonalCursor = 0;
        PushedSeq = 0;
        ServerSeqMax = 0;
        CatalogSince = DateTime.MinValue;
        CatalogAfterId = 0;
        LastHomeSyncUtc = null;
        LastHomeCatalogUtc = null;
    }

    public static string NormalizeServerUrl(string? url)
    {
        url = url?.Trim() ?? "";
        if (url.Length == 0) return "";
        if (!url.Contains("://")) url = "http://" + url;
        return url.EndsWith('/') ? url : url + "/";
    }
}

/// <summary>Feeds the shared TMDB client with the current app settings (always the latest values).</summary>
public sealed class AppTmdbOptions(AppSettings settings) : IOptionsMonitor<TmdbOptions>
{
    public TmdbOptions CurrentValue => new()
    {
        ApiKey = settings.TmdbApiKey,
        Region = settings.Region,
        Language = settings.Language,
    };

    public TmdbOptions Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<TmdbOptions, string?> listener) => null;
}

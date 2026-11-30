namespace MyWatchlist;

public class HttpsOptions
{
    public const string Section = "Https";

    /// <summary>Serve https:// URLs with an auto-generated self-signed certificate.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Redirect http:// requests to the https:// endpoint. Off by default: plain HTTP stays usable on the LAN.</summary>
    public bool RedirectHttp { get; set; }

    /// <summary>PFX location. Empty = "https-cert.pfx" next to the SQLite database.</summary>
    public string CertificatePath { get; set; } = "";

    /// <summary>Additional host names to include in the certificate (e.g. "watchlist.home").</summary>
    public List<string> ExtraHostNames { get; set; } = [];
}

public class SyncApiOptions
{
    public const string Section = "SyncApi";

    /// <summary>Optional shared secret. If set, the app must send it as "X-Sync-Token" header.</summary>
    public string Token { get; set; } = "";

    /// <summary>Hand the TMDB key to the app during sync, so it doesn't have to be typed on the phone.</summary>
    public bool ShareTmdbKey { get; set; } = true;
}

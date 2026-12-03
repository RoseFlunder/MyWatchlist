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

public class BackupOptions
{
    public const string Section = "Backup";

    /// <summary>Nightly copy of the database (watchlist, seen, ratings live only here and on the phones).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Backup folder. Empty = "backups" next to the SQLite database.</summary>
    public string Folder { get; set; } = "";

    /// <summary>Local hour of the nightly backup (0–23).</summary>
    public int Hour { get; set; } = 3;

    /// <summary>How many backups to keep (one per night = days).</summary>
    public int Keep { get; set; } = 14;
}

public class SyncApiOptions
{
    public const string Section = "SyncApi";

    /// <summary>Optional shared secret. If set, the app must send it as "X-Sync-Token" header.</summary>
    public string Token { get; set; } = "";

    /// <summary>Hand the TMDB key to the app during sync, so it doesn't have to be typed on the phone.</summary>
    public bool ShareTmdbKey { get; set; } = true;
}

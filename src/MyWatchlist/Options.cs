namespace MyWatchlist;

public class TmdbOptions
{
    public const string Section = "Tmdb";

    /// <summary>TMDB "API Read Access Token" (v4, starts with eyJ...) or classic v3 API key.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>ISO 3166-1 country used for watch provider availability.</summary>
    public string Region { get; set; } = "DE";

    /// <summary>Language for titles/overviews, e.g. "en-US" or "de-DE".</summary>
    public string Language { get; set; } = "en-US";
}

public class CatalogOptions
{
    public const string Section = "Catalog";

    public List<ProviderOptions> Providers { get; set; } = [];

    public double SyncIntervalHours { get; set; } = 6;

    /// <summary>Pages (20 items each) fetched per feed on a regular sync.</summary>
    public int PagesPerFeed { get; set; } = 5;

    /// <summary>Pages per feed on the very first sync of a provider (builds the baseline catalog).</summary>
    public int BaselinePagesPerFeed { get; set; } = 25;

    /// <summary>"What's new" includes titles released within this many days (plus detected new arrivals).</summary>
    public int WhatsNewDays { get; set; } = 60;

    /// <summary>"Latest releases" shows titles released within this many days.</summary>
    public int RecentReleaseDays { get; set; } = 180;

    /// <summary>"New on service" shows titles first seen within this many days.</summary>
    public int NewArrivalDays { get; set; } = 30;

    /// <summary>Availability not confirmed for this many days is treated as gone.</summary>
    public int StaleAfterDays { get; set; } = 30;

    /// <summary>Window for the TV "episodes aired recently" feed.</summary>
    public int AiringWindowDays { get; set; } = 21;
}

public class HttpsOptions
{
    public const string Section = "Https";

    /// <summary>Serve https:// URLs with an auto-generated self-signed certificate.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Redirect http:// requests to the https:// endpoint.</summary>
    public bool RedirectHttp { get; set; } = true;

    /// <summary>PFX location. Empty = "https-cert.pfx" next to the SQLite database.</summary>
    public string CertificatePath { get; set; } = "";

    /// <summary>Additional host names to include in the certificate (e.g. "watchlist.home").</summary>
    public List<string> ExtraHostNames { get; set; } = [];
}

public class ProviderOptions
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public List<int> TmdbProviderIds { get; set; } = [];
    public string Color { get; set; } = "#888";
}

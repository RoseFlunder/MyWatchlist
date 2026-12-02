using MyWatchlist.Data;

namespace MyWatchlist.Services;

/// <summary>Service filter choices besides a single service key.</summary>
public static class ServiceScopes
{
    public const string Mine = "@mine";
    public const string All = "@all";

    /// <summary>The services to filter by; null = any.</summary>
    public static IReadOnlyCollection<string>? Resolve(string scope, IReadOnlySet<string> myServices) => scope switch
    {
        Mine => myServices,
        All => null,
        _ => [scope],
    };
}

/// <summary>Per-circuit (per browser tab) filter state, so filters survive switching tabs in the app.</summary>
public sealed class UiState
{
    /// <summary>Service filter of Discover / To watch: <see cref="ServiceScopes"/> or a service key.</summary>
    public string ServiceScope { get; set; } = ServiceScopes.Mine;
    /// <summary>Service filter of Watchlist / Seen (they also hold titles that aren't on any service).</summary>
    public string ListServiceScope { get; set; } = ServiceScopes.All;
    public MediaType? MediaType { get; set; }
    public string? Genre { get; set; }

    /// <summary>
    /// Genres you never want to see while browsing (e.g. Animation). Kept per device in the browser's /
    /// app's local storage – loaded by MainLayout before any page shows.
    /// </summary>
    public HashSet<string> HiddenGenres { get; } = [];
    public bool DevicePrefsLoaded { get; set; }
    public string? Search { get; set; }
    public bool HideObscure { get; set; } = true;
    public bool HideSeen { get; set; } = true;
    public CatalogSort Sort { get; set; } = CatalogSort.Default;

    // Title search (kept while switching tabs)
    public string SearchQuery { get; set; } = "";
    /// <summary>Search: only titles on your services (otherwise everything TMDB finds).</summary>
    public bool SearchMyServicesOnly { get; set; }
    public MediaType? SearchMediaType { get; set; }
    /// <summary>Person whose titles are shown instead of the search results.</summary>
    public PersonHit? SearchPerson { get; set; }
}

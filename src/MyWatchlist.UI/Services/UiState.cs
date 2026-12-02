using MyWatchlist.Data;

namespace MyWatchlist.Services;

/// <summary>Per-circuit (per browser tab) filter state, so filters survive switching tabs in the app.</summary>
public sealed class UiState
{
    public string? ProviderKey { get; set; }
    public MediaType? MediaType { get; set; }
    public string? Genre { get; set; }
    public string? Search { get; set; }
    public bool HideObscure { get; set; } = true;
    public bool HideSeen { get; set; } = true;
    public CatalogSort Sort { get; set; } = CatalogSort.Default;

    // Title search (kept while switching tabs)
    public string SearchQuery { get; set; } = "";
    public bool SearchMyServicesOnly { get; set; }
    public MediaType? SearchMediaType { get; set; }
    /// <summary>Person whose titles are shown instead of the search results.</summary>
    public PersonHit? SearchPerson { get; set; }
}

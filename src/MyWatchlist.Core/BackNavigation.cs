namespace MyWatchlist;

/// <summary>
/// Where the phone's back button leads once nothing is open on top of the page (details screens and the
/// person view close first, see BackHandler.razor): sub-pages go to their parent tab, the other tabs to
/// Discover, and on Discover the app is left.
/// </summary>
public static class BackNavigation
{
    /// <param name="relativeUrl">The page's address relative to the app's base, e.g. "watchlist" or "?view=top".</param>
    /// <returns>The page to go to, or null to leave the app.</returns>
    public static string? TargetFor(string relativeUrl)
    {
        var path = "/" + relativeUrl.Split('?', '#')[0].Trim('/').ToLowerInvariant();
        return path switch
        {
            "/" => null,
            "/settings" => "/status",
            _ => "/",
        };
    }
}

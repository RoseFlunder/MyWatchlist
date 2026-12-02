using Microsoft.Extensions.DependencyInjection;
using MyWatchlist.Services;
using MyWatchlist.Sync;
using MyWatchlist.Tmdb;

namespace MyWatchlist;

public static class CoreServices
{
    /// <summary>
    /// The services both hosts (website and Android app) share: TMDB client, catalog, search, seasons and
    /// the catalog sync. Each host adds its database, options and its own extras.
    /// </summary>
    public static IServiceCollection AddMyWatchlistCore(this IServiceCollection services)
    {
        services.AddHttpClient(TmdbClient.HttpClientName, c =>
        {
            c.BaseAddress = new Uri("https://api.themoviedb.org/3/");
            c.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddSingleton<TmdbClient>();
        services.AddSingleton<SyncStatus>();
        services.AddSingleton<DataChanges>();
        services.AddSingleton<CatalogService>();
        services.AddSingleton<TitleSearchService>();
        services.AddSingleton<SeasonService>();
        services.AddSingleton<CatalogSyncService>();
        return services;
    }
}

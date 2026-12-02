using Microsoft.Extensions.Options;
using MyWatchlist.Sync;

namespace MyWatchlist;

/// <summary>HTTP endpoints the Android app uses to sync with the home server.</summary>
public static class SyncApi
{
    public static void MapSyncApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/sync").AddEndpointFilter(RequireToken);

        api.MapGet("/info", (IOptionsMonitor<TmdbOptions> tmdb, IOptionsMonitor<CatalogOptions> catalog, IOptionsMonitor<SyncApiOptions> sync) =>
            new SyncInfo(
                Server: Environment.MachineName,
                ServerTimeUtc: DateTime.UtcNow,
                Region: tmdb.CurrentValue.Region,
                Language: tmdb.CurrentValue.Language,
                TmdbApiKey: sync.CurrentValue.ShareTmdbKey && !string.IsNullOrWhiteSpace(tmdb.CurrentValue.ApiKey) ? tmdb.CurrentValue.ApiKey : null,
                Providers: catalog.CurrentValue.Providers));

        api.MapPost("/personal", (PersonalSyncRequest request, HomeSyncService sync, CancellationToken ct) =>
            sync.SyncPersonalAsync(request, ct));

        // Long poll: answers when anything changed since `known` (or after 45 s with the same version).
        api.MapGet("/changes", async (SyncChangeFeed feed, CancellationToken ct, long known = -1) =>
            new SyncChanges(await feed.WaitAsync(known, TimeSpan.FromSeconds(45), ct)));

        api.MapGet("/catalog", (HomeSyncService sync, CancellationToken ct, DateTime? since, int afterId = 0, int take = 1000) =>
            sync.GetCatalogAsync(since ?? DateTime.MinValue, afterId, take, ct));
    }

    private static async ValueTask<object?> RequireToken(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var expected = ctx.HttpContext.RequestServices.GetRequiredService<IOptionsMonitor<SyncApiOptions>>().CurrentValue.Token;
        if (!string.IsNullOrEmpty(expected) && ctx.HttpContext.Request.Headers["X-Sync-Token"] != expected)
            return Results.Unauthorized();
        return await next(ctx);
    }
}

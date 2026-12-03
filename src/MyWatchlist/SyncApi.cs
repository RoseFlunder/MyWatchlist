using Microsoft.Extensions.Options;
using MyWatchlist.Sync;

namespace MyWatchlist;

/// <summary>HTTP endpoints the Android app uses to sync with the home server.</summary>
public static class SyncApi
{
    public static void MapSyncApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/sync").AddEndpointFilter(RequireToken);

        api.MapGet("/info", async (IOptionsMonitor<TmdbOptions> tmdb, IOptionsMonitor<CatalogOptions> catalog, IOptionsMonitor<SyncApiOptions> sync,
                HomeSyncService home, CancellationToken ct) =>
            new SyncInfo(
                Server: Environment.MachineName,
                ServerTimeUtc: DateTime.UtcNow,
                Region: tmdb.CurrentValue.Region,
                Language: tmdb.CurrentValue.Language,
                TmdbApiKey: sync.CurrentValue.ShareTmdbKey && !string.IsNullOrWhiteSpace(tmdb.CurrentValue.ApiKey) ? tmdb.CurrentValue.ApiKey : null,
                Providers: catalog.CurrentValue.Providers,
                ProtocolVersion: SyncProtocol.Version,
                PersonalSeqMax: await home.GetPersonalSeqMaxAsync(ct)));

        api.MapPost("/personal", (PersonalSyncRequest request, HomeSyncService sync, CancellationToken ct) =>
            sync.SyncPersonalAsync(request, ct))
            .AddEndpointFilter(RequireProtocol);

        // Long poll: answers when anything changed since `known` – an edit on the website, a phone's sync,
        // a catalog sync – or after 45 s with the same version.
        api.MapGet("/changes", async (DataChanges changes, CancellationToken ct, long known = -1) =>
            new SyncChanges(await changes.WaitAsync(known, TimeSpan.FromSeconds(45), ct)));

        api.MapGet("/catalog", (HomeSyncService sync, CancellationToken ct, DateTime? since, int afterId = 0, int take = 1000) =>
            sync.GetCatalogAsync(since ?? DateTime.MinValue, afterId, take, ct));
    }

    // An older app would reset fields it doesn't know (e.g. seen seasons), so it may not write personal data.
    private static async ValueTask<object?> RequireProtocol(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        if (!int.TryParse(ctx.HttpContext.Request.Headers[SyncProtocol.Header], out var version) || version != SyncProtocol.Version)
            return Results.Problem(statusCode: StatusCodes.Status426UpgradeRequired, title: "App and server versions differ",
                detail: $"This server syncs with protocol version {SyncProtocol.Version}. Update the app (or the server).");
        return await next(ctx);
    }

    private static async ValueTask<object?> RequireToken(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var expected = ctx.HttpContext.RequestServices.GetRequiredService<IOptionsMonitor<SyncApiOptions>>().CurrentValue.Token;
        if (!string.IsNullOrEmpty(expected) && ctx.HttpContext.Request.Headers["X-Sync-Token"] != expected)
            return Results.Unauthorized();
        return await next(ctx);
    }
}

using Microsoft.EntityFrameworkCore;
using MyWatchlist.Data;

namespace MyWatchlist.Sync;

/// <summary>
/// Takes over catalog data (titles, availability incl. "new on service" info, genres) from the home server.
/// Personal data (watchlist / seen / rating) is never touched here – that is merged separately.
/// </summary>
public static class CatalogImport
{
    public static async Task<int> ApplyPageAsync(AppDbContext db, CatalogSyncResponse page, CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        if (page.Genres.Count > 0)
        {
            var genres = await db.Genres.ToDictionaryAsync(g => (g.Id, g.MediaType), ct);
            foreach (var g in page.Genres)
            {
                if (genres.TryGetValue((g.Id, g.MediaType), out var existing)) existing.Name = g.Name;
                else db.Genres.Add(new Genre { Id = g.Id, MediaType = g.MediaType, Name = g.Name });
            }
        }

        foreach (var group in page.Titles.GroupBy(t => t.Title.MediaType))
        {
            var type = group.Key;
            var ids = group.Select(t => t.Title.TmdbId).Distinct().ToList();
            var titles = await db.Titles
                .Include(t => t.Availabilities)
                .Where(t => t.MediaType == type && ids.Contains(t.TmdbId))
                .ToDictionaryAsync(t => t.TmdbId, ct);

            foreach (var incoming in group)
            {
                if (!titles.TryGetValue(incoming.Title.TmdbId, out var title))
                {
                    title = new Title { TmdbId = incoming.Title.TmdbId, MediaType = type, CreatedAtUtc = now };
                    db.Titles.Add(title);
                    titles[title.TmdbId] = title;
                }

                incoming.Title.ApplyTo(title);
                title.UpdatedAtUtc = now;
                if (incoming.LastAiringSeenAtUtc is { } airing && (title.LastAiringSeenAtUtc is null || airing > title.LastAiringSeenAtUtc))
                    title.LastAiringSeenAtUtc = airing;
                if (incoming.LatestSeason is not null) // older servers don't send it
                {
                    title.LatestSeason = incoming.LatestSeason;
                    title.LatestSeasonStartUtc = incoming.LatestSeasonStartUtc;
                }

                foreach (var a in incoming.Availabilities)
                {
                    var av = title.Availabilities.FirstOrDefault(x => x.ProviderKey == a.ProviderKey);
                    if (av is null)
                    {
                        title.Availabilities.Add(new Availability
                        {
                            ProviderKey = a.ProviderKey,
                            FirstSeenAtUtc = a.FirstSeenAtUtc,
                            LastSeenAtUtc = a.LastSeenAtUtc,
                            IsBaseline = a.IsBaseline,
                        });
                    }
                    else
                    {
                        // The server watches the services continuously, so its "first seen" is the better one.
                        av.FirstSeenAtUtc = a.FirstSeenAtUtc;
                        av.IsBaseline = a.IsBaseline;
                        if (a.LastSeenAtUtc > av.LastSeenAtUtc) av.LastSeenAtUtc = a.LastSeenAtUtc;
                    }
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return page.Titles.Count;
    }
}

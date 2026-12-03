using Microsoft.EntityFrameworkCore;
using MyWatchlist.Data;

namespace MyWatchlist.Sync;

/// <summary>
/// Merges personal data (watchlist / seen / rating) between devices and exports the catalog.
/// Runs on the home server; the merge logic is shared with the app (same "newest change wins" rule).
/// </summary>
public sealed class HomeSyncService(IDbContextFactory<AppDbContext> dbFactory, DataChanges dataChanges, ILogger<HomeSyncService> logger)
{
    // Changes committed slightly after the cursor was taken would otherwise be missed;
    // re-sending a few seconds of changes is harmless because applying them is idempotent.
    private static readonly long CursorSafetyTicks = TimeSpan.FromSeconds(10).Ticks;

    public async Task<PersonalSyncResponse> SyncPersonalAsync(PersonalSyncRequest request, CancellationToken ct)
    {
        var cursor = Math.Max(0, PersonalSeqClock.Next() - CursorSafetyTicks);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var (applied, ignored) = await ApplyPersonalChangesAsync(db, request.Changes, ct);
        applied += await ApplySettingChangesAsync(db, request.Settings ?? [], ct);
        if (applied > 0) dataChanges.Notify(DataChangeKind.Personal, byUser: false); // open pages and the other phone see it

        var since = request.Since;
        var changes = await db.Titles.AsNoTracking()
            .Where(t => t.PersonalSeq > since && t.PersonalUpdatedAtUtc != null)
            .OrderBy(t => t.PersonalSeq)
            .ToListAsync(ct);

        var settings = await db.SharedSettings.AsNoTracking().Where(s => s.Seq > since).ToListAsync(ct);

        logger.LogInformation("Personal sync: {Applied} applied, {Ignored} ignored, {Out} sent back", applied, ignored, changes.Count + settings.Count);
        return new PersonalSyncResponse(cursor, applied, ignored, changes.Select(ToPersonalChange).ToList(),
            settings.Select(s => new SettingChange(s.Key, s.Value, s.UpdatedAtUtc)).ToList(),
            await PersonalSeqMaxAsync(db, ct));
    }

    /// <summary>Change marker of the newest personal data (titles and shared settings); 0 if there is none.</summary>
    public async Task<long> GetPersonalSeqMaxAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await PersonalSeqMaxAsync(db, ct);
    }

    private static async Task<long> PersonalSeqMaxAsync(AppDbContext db, CancellationToken ct) =>
        Math.Max(await db.Titles.MaxAsync(t => (long?)t.PersonalSeq, ct) ?? 0, await db.SharedSettings.MaxAsync(s => (long?)s.Seq, ct) ?? 0);

    /// <summary>
    /// True if the server's data is older than at the client's last sync – it was restored from a backup – so
    /// the client must send all of its data again (changes it had already sent may be missing on the server).
    /// </summary>
    public static bool ServerWentBack(long rememberedSeqMax, long? serverSeqMax) =>
        rememberedSeqMax > 0 && serverSeqMax is { } now && now < rememberedSeqMax;

    /// <summary>Applies household settings with "newest wins"; returns how many changed.</summary>
    public static async Task<int> ApplySettingChangesAsync(AppDbContext db, IReadOnlyCollection<SettingChange> changes,
        CancellationToken ct, bool markAsLocalChange = true)
    {
        var applied = 0;
        foreach (var c in changes.Where(c => !string.IsNullOrEmpty(c.Key)).OrderBy(c => c.UpdatedAtUtc))
        {
            var setting = await db.SharedSettings.FindAsync([c.Key], ct);
            if (setting is null)
            {
                setting = new SharedSetting { Key = c.Key };
                db.SharedSettings.Add(setting);
            }
            else if (setting.UpdatedAtUtc >= c.UpdatedAtUtc)
            {
                continue;
            }
            setting.Value = c.Value;
            setting.UpdatedAtUtc = c.UpdatedAtUtc;
            if (markAsLocalChange) setting.Seq = PersonalSeqClock.Next();
            applied++;
        }
        await db.SaveChangesAsync(ct);
        return applied;
    }

    /// <summary>
    /// Applies changes with "newest wins" for each part (watchlist, seen incl. seasons, rating) on its own,
    /// so different parts changed on two devices both survive. Unknown titles are created from the change's snapshot.
    /// </summary>
    /// <param name="markAsLocalChange">
    /// Stamp a new change marker (server: so other devices get it). Devices pass false for what they receive,
    /// so it isn't sent back to the server.
    /// </param>
    public static async Task<(int Applied, int Ignored)> ApplyPersonalChangesAsync(AppDbContext db, IReadOnlyCollection<PersonalChange> changes,
        CancellationToken ct, bool markAsLocalChange = true)
    {
        if (changes.Count == 0) return (0, 0);
        var applied = 0;
        var ignored = 0;
        var now = DateTime.UtcNow;

        foreach (var group in changes.GroupBy(c => c.MediaType))
        {
            var ids = group.Select(c => c.TmdbId).Distinct().ToList();
            var type = group.Key;
            var titles = await db.Titles
                .Where(t => t.MediaType == type && ids.Contains(t.TmdbId))
                .ToDictionaryAsync(t => t.TmdbId, ct);

            // If a device sent the same title twice, the newest entry counts.
            foreach (var c in group.OrderBy(c => c.UpdatedAtUtc))
            {
                if (c.MyRating is < 1 or > 10) { ignored++; continue; }

                if (!titles.TryGetValue(c.TmdbId, out var title))
                {
                    if (c.Title is null) { ignored++; continue; }
                    title = new Title { TmdbId = c.TmdbId, MediaType = c.MediaType, CreatedAtUtc = now, UpdatedAtUtc = now };
                    c.Title.ApplyTo(title);
                    db.Titles.Add(title);
                    titles[c.TmdbId] = title;
                }

                if (!Merge(title, c)) { ignored++; continue; }
                if (markAsLocalChange) title.PersonalSeq = PersonalSeqClock.Next();
                applied++;
            }
        }

        await db.SaveChangesAsync(ct);
        return (applied, ignored);
    }

    /// <summary>Takes over every part of the change that is newer than ours. False if nothing was newer.</summary>
    public static bool Merge(Title title, PersonalChange c)
    {
        var fallback = title.PersonalUpdatedAtUtc; // titles from before per-part timestamps
        bool Newer(DateTime? incoming, DateTime? current)
        {
            var theirs = incoming ?? c.UpdatedAtUtc;
            var ours = current ?? fallback;
            return ours is null || theirs > ours;
        }

        var changed = false;
        if (Newer(c.WatchlistUpdatedAtUtc, title.WatchlistUpdatedAtUtc))
        {
            title.OnWatchlist = c.OnWatchlist;
            title.WatchlistUpdatedAtUtc = c.WatchlistUpdatedAtUtc ?? c.UpdatedAtUtc;
            changed = true;
        }
        if (Newer(c.SeenUpdatedAtUtc, title.SeenUpdatedAtUtc))
        {
            title.SeenAtUtc = c.SeenAtUtc;
            title.SeenSeasons = c.SeenSeasons;
            title.SeenUpdatedAtUtc = c.SeenUpdatedAtUtc ?? c.UpdatedAtUtc;
            changed = true;
        }
        if (Newer(c.RatingUpdatedAtUtc, title.RatingUpdatedAtUtc))
        {
            title.MyRating = c.MyRating;
            title.RatingUpdatedAtUtc = c.RatingUpdatedAtUtc ?? c.UpdatedAtUtc;
            changed = true;
        }
        if (!changed) return false;

        // A rating means "seen", "unseen" clears the rating: if the merge mixed the two, the newer one decides.
        if (title is { MyRating: not null, SeenAtUtc: null })
        {
            var ratedAt = title.RatingUpdatedAtUtc ?? DateTime.MinValue;
            if (ratedAt > (title.SeenUpdatedAtUtc ?? DateTime.MinValue))
            {
                title.SeenAtUtc = ratedAt;
                title.SeenUpdatedAtUtc = ratedAt;
            }
            else
            {
                title.MyRating = null;
                title.RatingUpdatedAtUtc = title.SeenUpdatedAtUtc;
            }
        }

        title.PersonalUpdatedAtUtc = new[] { title.WatchlistUpdatedAtUtc, title.SeenUpdatedAtUtc, title.RatingUpdatedAtUtc, title.PersonalUpdatedAtUtc }.Max();
        return true;
    }

    public static PersonalChange ToPersonalChange(Title t) =>
        new(t.TmdbId, t.MediaType, t.OnWatchlist, t.SeenAtUtc, t.MyRating, t.PersonalUpdatedAtUtc ?? DateTime.MinValue, TitleSnapshot.From(t), t.SeenSeasons,
            t.WatchlistUpdatedAtUtc ?? t.PersonalUpdatedAtUtc, t.SeenUpdatedAtUtc ?? t.PersonalUpdatedAtUtc, t.RatingUpdatedAtUtc ?? t.PersonalUpdatedAtUtc);

    /// <summary>Catalog titles (with availability) updated after the cursor, oldest first, in pages.</summary>
    public async Task<CatalogSyncResponse> GetCatalogAsync(DateTime since, int afterId, int take, CancellationToken ct)
    {
        take = Math.Clamp(take, 1, 2000);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var page = await db.Titles.AsNoTracking()
            .Include(t => t.Availabilities)
            .Where(t => t.UpdatedAtUtc > since || (t.UpdatedAtUtc == since && t.Id > afterId))
            .OrderBy(t => t.UpdatedAtUtc).ThenBy(t => t.Id)
            .Take(take + 1)
            .ToListAsync(ct);

        var hasMore = page.Count > take;
        if (hasMore) page.RemoveAt(page.Count - 1);
        var last = page.LastOrDefault();

        // Genres are tiny: always included on the first page.
        var genres = since == DateTime.MinValue && afterId == 0
            ? await db.Genres.AsNoTracking().Select(g => new GenreDto(g.Id, g.MediaType, g.Name)).ToListAsync(ct)
            : [];

        return new CatalogSyncResponse(
            page.Select(t => new CatalogTitle(
                TitleSnapshot.From(t),
                t.LastAiringSeenAtUtc,
                t.Availabilities.Select(a => new AvailabilityDto(a.ProviderKey, a.FirstSeenAtUtc, a.LastSeenAtUtc, a.IsBaseline)).ToList(),
                t.LatestSeason, t.LatestSeasonStartUtc))
                .ToList(),
            genres,
            last?.UpdatedAtUtc ?? since,
            last?.Id ?? afterId,
            hasMore);
    }
}

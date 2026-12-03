using Microsoft.EntityFrameworkCore;
using MyWatchlist.Data;

namespace MyWatchlist.Sync;

/// <summary>What a device remembers between personal syncs (the app keeps it in its preferences).</summary>
public sealed class PersonalSyncState
{
    /// <summary>Server cursor: "send me what changed after this".</summary>
    public long Cursor { get; set; }
    /// <summary>Local change marker up to which changes have been sent.</summary>
    public long PushedSeq { get; set; }
    /// <summary>The server's newest change marker after the last sync, to notice a restored server.</summary>
    public long ServerSeqMax { get; set; }
}

public sealed record PersonalSyncResult(int Sent, int Received, bool ServerWasRestored);

/// <summary>
/// The device side of the personal sync (watchlist, seen, ratings, shared settings), without the HTTP part:
/// what to send, applying the answer, and the remembered state. <c>HomeSyncClient</c> in the app runs it.
/// </summary>
public static class PersonalSyncClient
{
    /// <param name="serverSeqMax">The server's newest change marker from /api/sync/info (null if it can't tell).</param>
    /// <param name="send">Sends the request to the server and returns its answer.</param>
    public static async Task<PersonalSyncResult> SyncAsync(AppDbContext db, PersonalSyncState state, long? serverSeqMax,
        Func<PersonalSyncRequest, CancellationToken, Task<PersonalSyncResponse>> send, CancellationToken ct)
    {
        // Restored from a backup: what was already sent may be missing there – send everything again.
        var restored = HomeSyncService.ServerWentBack(state.ServerSeqMax, serverSeqMax);
        if (restored)
        {
            state.PushedSeq = 0;
            state.Cursor = 0;
        }

        // Everything changed locally since the last push (all personal data on the first sync or after a reset).
        // Local edits get markers from the same clock, so all edits before this one are in the query below,
        // and edits made while syncing get a later marker and go out next time.
        var sentUpTo = PersonalSeqClock.Next();
        var pushedSeq = state.PushedSeq;
        var dirty = await db.Titles.AsNoTracking()
            .Where(t => t.PersonalUpdatedAtUtc != null && (pushedSeq == 0 || t.PersonalSeq > pushedSeq))
            .ToListAsync(ct);
        var dirtySettings = await db.SharedSettings.AsNoTracking()
            .Where(s => pushedSeq == 0 || s.Seq > pushedSeq)
            .ToListAsync(ct);

        var response = await send(new PersonalSyncRequest(state.Cursor,
            dirty.Select(HomeSyncService.ToPersonalChange).ToList(),
            dirtySettings.Select(s => new SettingChange(s.Key, s.Value, s.UpdatedAtUtc)).ToList()), ct);

        // The server's changes win where they are newer (same rule as on the server). They are not marked as
        // local changes, so they aren't sent back to the server next time.
        var (applied, _) = await HomeSyncService.ApplyPersonalChangesAsync(db, response.Changes, ct, markAsLocalChange: false);
        applied += await HomeSyncService.ApplySettingChangesAsync(db, response.Settings ?? [], ct, markAsLocalChange: false);

        var pushed = dirty.Select(t => t.PersonalSeq).Concat(dirtySettings.Select(s => s.Seq)).DefaultIfEmpty(0).Max();
        state.PushedSeq = Math.Max(Math.Max(pushedSeq, pushed), sentUpTo);
        state.Cursor = response.Cursor;
        if (response.PersonalSeqMax is { } seqMax) state.ServerSeqMax = seqMax;
        return new PersonalSyncResult(dirty.Count + dirtySettings.Count, applied, restored);
    }

    /// <summary>Null if app and server can sync; otherwise what to tell the user.</summary>
    public static string? ProtocolProblem(int serverVersion)
    {
        if (serverVersion == SyncProtocol.Version) return null;
        var update = serverVersion < SyncProtocol.Version ? "the home server" : "this app";
        return $"Not synced: {update} is out of date (sync version {serverVersion} vs. {SyncProtocol.Version}). Update {update} – your changes are kept.";
    }

    private static readonly TimeSpan RetryMin = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RetryMax = TimeSpan.FromMinutes(5);

    /// <summary>Waiting for changes failed this many times in a row (not at home…): how long to wait before trying again.</summary>
    public static TimeSpan WatchRetryDelay(int failures) =>
        TimeSpan.FromTicks(Math.Min(RetryMax.Ticks, RetryMin.Ticks << Math.Clamp(failures - 1, 0, 5)));
}

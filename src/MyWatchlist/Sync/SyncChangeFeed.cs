namespace MyWatchlist.Sync;

/// <summary>
/// Version number that goes up whenever watchlist / seen / ratings or the catalog changed on this server
/// (website, a phone's sync, catalog sync). Phones long-poll it (GET /api/sync/changes) while the app is
/// open, so a change from one phone reaches the other within seconds.
/// </summary>
public sealed class SyncChangeFeed
{
    private long _version;
    private event Action? Bumped;

    public long Version => Interlocked.Read(ref _version);

    public void Bump()
    {
        Interlocked.Increment(ref _version);
        Bumped?.Invoke();
    }

    /// <summary>Returns as soon as the version differs from <paramref name="known"/>, or after <paramref name="timeout"/>.</summary>
    public async Task<long> WaitAsync(long known, TimeSpan timeout, CancellationToken ct)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnBumped() => changed.TrySetResult();
        Bumped += OnBumped;
        try
        {
            if (Version == known) await changed.Task.WaitAsync(timeout, ct);
        }
        catch (TimeoutException) { }
        finally
        {
            Bumped -= OnBumped;
        }
        return Version;
    }
}

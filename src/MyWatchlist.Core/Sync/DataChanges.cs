namespace MyWatchlist.Sync;

public enum DataChangeKind
{
    /// <summary>Watchlist, seen, seasons, ratings or a shared setting ("My services").</summary>
    Personal,
    /// <summary>Titles or availability (catalog sync, catalog taken over from the home server).</summary>
    Catalog,
}

/// <param name="ByUser">An edit made on this device (e.g. a tap on "Watchlist"), not data that came in by a sync.</param>
public sealed record DataChange(DataChangeKind Kind, bool ByUser);

/// <summary>
/// The one place that announces "data changed", on the website and in the app. Who reacts:
/// <list type="bullet">
/// <item>Lists reload on changes not made by the user here (the user's own edit is already on screen).</item>
/// <item>The app pushes the user's own personal changes to the home server (<c>HomeSyncClient</c>).</item>
/// <item>The server answers the phones' long poll on any change (<see cref="WaitAsync"/>, GET /api/sync/changes).</item>
/// </list>
/// </summary>
public sealed class DataChanges
{
    private long _version;

    /// <summary>Goes up with every change.</summary>
    public long Version => Interlocked.Read(ref _version);

    public event Action<DataChange>? Changed;

    public void Notify(DataChangeKind kind, bool byUser)
    {
        Interlocked.Increment(ref _version);
        Changed?.Invoke(new DataChange(kind, byUser));
    }

    /// <summary>Returns as soon as <see cref="Version"/> differs from <paramref name="known"/>, or after <paramref name="timeout"/>.</summary>
    public async Task<long> WaitAsync(long known, TimeSpan timeout, CancellationToken ct)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(DataChange _) => changed.TrySetResult();
        Changed += OnChanged;
        try
        {
            if (Version == known) await changed.Task.WaitAsync(timeout, ct);
        }
        catch (TimeoutException) { }
        finally
        {
            Changed -= OnChanged;
        }
        return Version;
    }
}

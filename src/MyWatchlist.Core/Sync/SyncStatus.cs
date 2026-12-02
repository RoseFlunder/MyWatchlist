namespace MyWatchlist.Sync;

/// <summary>In-memory, observable state of the catalog sync (shown in the UI).</summary>
public sealed class SyncStatus
{
    private readonly Lock _lock = new();

    public bool IsRunning { get; private set; }
    public string? Message { get; private set; }
    public DateTime? LastFinishedAtUtc { get; private set; }

    /// <summary>
    /// Goes up whenever a sync changed titles or personal data (catalog sync, home sync in either
    /// direction), so open lists know to reload.
    /// </summary>
    public int DataVersion { get; private set; }

    public event Action? Changed;

    public void Update(bool? running = null, string? message = null, DateTime? finishedAtUtc = null)
    {
        lock (_lock)
        {
            if (running is not null) IsRunning = running.Value;
            if (message is not null) Message = message;
            if (finishedAtUtc is not null)
            {
                LastFinishedAtUtc = finishedAtUtc;
                DataVersion++;
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Data changed outside the catalog sync (e.g. watchlist / seen synced from another device).</summary>
    public void NotifyDataChanged()
    {
        lock (_lock) DataVersion++;
        Changed?.Invoke();
    }
}

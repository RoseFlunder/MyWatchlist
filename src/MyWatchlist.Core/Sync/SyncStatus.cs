namespace MyWatchlist.Sync;

/// <summary>In-memory, observable state of the catalog sync (shown in the UI). Data changes: <see cref="DataChanges"/>.</summary>
public sealed class SyncStatus
{
    private readonly Lock _lock = new();

    public bool IsRunning { get; private set; }
    public string? Message { get; private set; }
    public DateTime? LastFinishedAtUtc { get; private set; }

    public event Action? Changed;

    public void Update(bool? running = null, string? message = null, DateTime? finishedAtUtc = null)
    {
        lock (_lock)
        {
            if (running is not null) IsRunning = running.Value;
            if (message is not null) Message = message;
            if (finishedAtUtc is not null) LastFinishedAtUtc = finishedAtUtc;
        }
        Changed?.Invoke();
    }
}

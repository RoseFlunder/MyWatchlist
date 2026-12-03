using Microsoft.Extensions.Options;

namespace MyWatchlist.Backup;

/// <summary>Backs up the database every night at <see cref="BackupOptions.Hour"/>, and at startup if the last one is over a day old.</summary>
public sealed class BackupWorker(DatabaseBackup backup, IOptions<BackupOptions> options, ILogger<BackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Missed nights (server was off): catch up shortly after startup.
            if (backup.LastBackupTime() is not { } last || DateTime.Now - last > TimeSpan.FromHours(24))
            {
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                await RunAsync(stoppingToken);
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                var wait = UntilNext(DateTime.Now, options.Value.Hour);
                logger.LogInformation("Next database backup in {Wait}", wait);
                await Task.Delay(wait, stoppingToken);
                await RunAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await backup.CreateAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Keep the server running; the next night tries again.
            logger.LogError(ex, "Database backup failed");
        }
    }

    /// <summary>Time until the next <paramref name="hour"/>:00 local time.</summary>
    public static TimeSpan UntilNext(DateTime now, int hour)
    {
        var next = now.Date.AddHours(Math.Clamp(hour, 0, 23));
        if (next <= now) next = next.AddDays(1);
        return next - now;
    }
}

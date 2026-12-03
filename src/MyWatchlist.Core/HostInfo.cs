namespace MyWatchlist;

/// <summary>Tells the shared UI where it runs (website or Android app). Registered by each host.</summary>
public sealed class HostInfo
{
    /// <summary>True inside the Android app.</summary>
    public bool IsApp { get; init; }

    /// <summary>Route of the host's own settings page, if any (e.g. "settings" in the app).</summary>
    public string? SettingsPath { get; init; }

    /// <summary>Website only: URL of the Android app download, or null while no APK is available.</summary>
    public Func<string?>? AppDownloadUrl { get; init; }

    /// <summary>Website only: state of the nightly database backup, for the Status page.</summary>
    public Func<string?>? BackupSummary { get; init; }

    /// <summary>Optional component shown on the Status page (the app's home-sync panel).</summary>
    public Type? StatusPanel { get; init; }
}

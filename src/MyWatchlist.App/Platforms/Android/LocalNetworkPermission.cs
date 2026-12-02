namespace MyWatchlist.App;

/// <summary>
/// Android 17+ "local network" runtime permission (group "Nearby devices"). Apps targeting API 37 need it
/// to open connections to devices on the home network – without it they simply time out.
/// </summary>
public sealed class LocalNetworkPermission : Permissions.BasePlatformPermission
{
    public const string Name = "android.permission.ACCESS_LOCAL_NETWORK";

    public override (string androidPermission, bool isRuntime)[] RequiredPermissions => [(Name, true)];

    /// <summary>True if the home network may be used – without asking.</summary>
    public static async Task<bool> IsGrantedAsync() =>
        !OperatingSystem.IsAndroidVersionAtLeast(37)
        || await MainThread.InvokeOnMainThreadAsync(() => Permissions.CheckStatusAsync<LocalNetworkPermission>()) == PermissionStatus.Granted;

    /// <summary>True if the home network may be used – asks the user once if needed.</summary>
    public static async Task<bool> EnsureAsync()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(37)) return true;

        return await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            if (await Permissions.CheckStatusAsync<LocalNetworkPermission>() == PermissionStatus.Granted) return true;
            return await Permissions.RequestAsync<LocalNetworkPermission>() == PermissionStatus.Granted;
        });
    }
}

/// <summary>The user didn't allow local network access (Android 17+).</summary>
public sealed class LocalNetworkDeniedException() : Exception("Local network access not allowed");

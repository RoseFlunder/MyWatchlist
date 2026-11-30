using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;

namespace MyWatchlist.App;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Dark app: light status bar / navigation bar icons.
        if (Window is { } window)
        {
            var insets = WindowCompat.GetInsetsController(window, window.DecorView);
            insets.AppearanceLightStatusBars = false;
            insets.AppearanceLightNavigationBars = false;
        }
    }
}

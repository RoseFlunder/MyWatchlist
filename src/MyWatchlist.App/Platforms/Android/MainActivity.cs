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
        if (Window is { } window && WindowCompat.GetInsetsController(window, window.DecorView) is { } insets)
        {
            insets.AppearanceLightStatusBars = false;
            insets.AppearanceLightNavigationBars = false;

            // No light gray scrim behind the 3-button navigation bar (e.g. Samsung's default):
            // the app's dark background shows through instead. The page itself stays clear of the
            // system bars via SafeAreaEdges in MainPage.xaml.
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
                window.NavigationBarContrastEnforced = false;
        }
    }
}

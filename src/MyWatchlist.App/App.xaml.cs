namespace MyWatchlist.App;

public partial class App : Application
{
    private readonly CatalogSyncScheduler _scheduler;
    private readonly HomeSyncClient _homeSync;

    public App(CatalogSyncScheduler scheduler, HomeSyncClient homeSync)
    {
        InitializeComponent();
        _scheduler = scheduler;
        _homeSync = homeSync;
        _homeSync.Start(); // syncs after own changes and when Wi-Fi comes up
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new MainPage()) { Title = "Watchlist" };
        // On start and whenever the app comes back: sync with home (if reachable), refresh from TMDB if due.
        window.Created += (_, _) => OnForeground();
        window.Resumed += (_, _) => OnForeground();
        return window;
    }

    private void OnForeground()
    {
        _homeSync.SyncIfDue();
        _scheduler.RunIfDue();
    }
}

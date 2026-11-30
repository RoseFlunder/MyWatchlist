namespace MyWatchlist.App;

public partial class App : Application
{
    private readonly CatalogSyncScheduler _scheduler;

    public App(CatalogSyncScheduler scheduler)
    {
        InitializeComponent();
        _scheduler = scheduler;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new MainPage()) { Title = "Watchlist" };
        // Refresh the catalog from TMDB on start and whenever the app comes back (if the last sync is old enough).
        window.Created += (_, _) => _scheduler.RunIfDue();
        window.Resumed += (_, _) => _scheduler.RunIfDue();
        return window;
    }
}

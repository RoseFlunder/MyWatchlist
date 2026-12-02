using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MyWatchlist.Data;
using MyWatchlist.Services;
using MyWatchlist.Sync;
using MyWatchlist.Tmdb;

namespace MyWatchlist.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts => fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular"));

        builder.Services.AddMauiBlazorWebView();
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        // Default catalog settings (services, sync sizes) from the embedded appsettings.json.
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MyWatchlist.App.appsettings.json")!)
            builder.Configuration.AddJsonStream(stream);
        builder.Services.Configure<CatalogOptions>(builder.Configuration.GetSection(CatalogOptions.Section));

        // TMDB key / region / language come from the app's settings page.
        builder.Services.AddSingleton<AppSettings>();
        builder.Services.AddSingleton<IOptionsMonitor<TmdbOptions>, AppTmdbOptions>();

        // The phone's own database.
        var dbPath = Path.Combine(FileSystem.AppDataDirectory, "mywatchlist.db");
        var connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
        builder.Services.AddDbContextFactory<AppDbContext>(o => o.UseSqlite(connectionString));

        builder.Services.AddHttpClient(TmdbClient.HttpClientName, c =>
        {
            c.BaseAddress = new Uri("https://api.themoviedb.org/3/");
            c.Timeout = TimeSpan.FromSeconds(30);
        });
        builder.Services.AddSingleton<TmdbClient>();
        builder.Services.AddSingleton<SyncStatus>();
        builder.Services.AddSingleton<SeasonService>();
        builder.Services.AddSingleton<CatalogSyncService>();
        builder.Services.AddSingleton<CatalogService>();
        builder.Services.AddSingleton<CatalogSyncScheduler>();
        builder.Services.AddSingleton<TitleSearchService>();

        // Sync with the home server (address set in the app settings, per request).
        builder.Services.AddHttpClient(HomeSyncClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(60));
        builder.Services.AddSingleton<HomeSyncClient>();

        builder.Services.AddSingleton(new HostInfo
        {
            IsApp = true,
            SettingsPath = "settings",
            StatusPanel = typeof(Components.HomeSyncPanel),
        });
        builder.Services.AddScoped<UiState>();

        var app = builder.Build();

        // Create / upgrade the local database.
        using (var db = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext())
        {
            db.Database.Migrate();
            db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        }

        return app;
    }
}

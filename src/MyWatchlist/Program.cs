using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MyWatchlist;
using MyWatchlist.Components;
using MyWatchlist.Data;
using MyWatchlist.Services;
using MyWatchlist.Sync;
using MyWatchlist.Tmdb;

var builder = WebApplication.CreateBuilder(args);

// Allow running as a systemd service on the Raspberry Pi (no-op elsewhere).
builder.Host.UseSystemd();

builder.Services.Configure<TmdbOptions>(builder.Configuration.GetSection(TmdbOptions.Section));
builder.Services.Configure<CatalogOptions>(builder.Configuration.GetSection(CatalogOptions.Section));

// SQLite: relative paths are resolved against the content root, the folder is created if missing.
var csb = new SqliteConnectionStringBuilder(builder.Configuration.GetConnectionString("Default") ?? "Data Source=App_Data/mywatchlist.db");
if (!Path.IsPathRooted(csb.DataSource))
    csb.DataSource = Path.Combine(builder.Environment.ContentRootPath, csb.DataSource);
Directory.CreateDirectory(Path.GetDirectoryName(csb.DataSource)!);
builder.Services.AddDbContextFactory<AppDbContext>(o => o.UseSqlite(csb.ToString()));

builder.Services.AddHttpClient(TmdbClient.HttpClientName, c =>
{
    c.BaseAddress = new Uri("https://api.themoviedb.org/3/");
    c.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddSingleton<TmdbClient>();
builder.Services.AddSingleton<SyncStatus>();
builder.Services.AddSingleton<CatalogSyncService>();
builder.Services.AddSingleton<CatalogService>();
builder.Services.AddScoped<UiState>();
builder.Services.AddHostedService<SyncWorker>();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

// Create / upgrade the database schema on startup.
await using (var scope = app.Services.CreateAsyncScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
    await using var db = await factory.CreateDbContextAsync();
    await db.Database.MigrateAsync();
    // WAL = better concurrency between the sync job and the UI.
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MyWatchlist;
using MyWatchlist.Backup;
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
builder.Services.Configure<SyncApiOptions>(builder.Configuration.GetSection(SyncApiOptions.Section));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

// SQLite: relative paths are resolved against the content root, the folder is created if missing.
var csb = new SqliteConnectionStringBuilder(builder.Configuration.GetConnectionString("Default") ?? "Data Source=App_Data/mywatchlist.db");
if (!Path.IsPathRooted(csb.DataSource))
    csb.DataSource = Path.Combine(builder.Environment.ContentRootPath, csb.DataSource);
Directory.CreateDirectory(Path.GetDirectoryName(csb.DataSource)!);
builder.Services.AddDbContextFactory<AppDbContext>(o => o.UseSqlite(csb.ToString()));

// Android app download: deploy/publish-android.ps1 puts MyWatchlist.apk into "downloads" next to the database.
var downloadsDir = Path.Combine(Path.GetDirectoryName(csb.DataSource)!, "downloads");
Directory.CreateDirectory(downloadsDir);
const string ApkName = "MyWatchlist.apk";

// HTTPS: every https:// URL in ASPNETCORE_URLS / --urls gets a self-signed certificate (created next to the DB).
var https = builder.Configuration.GetSection(HttpsOptions.Section).Get<HttpsOptions>() ?? new HttpsOptions();
if (https.Enabled)
{
    var certPath = string.IsNullOrWhiteSpace(https.CertificatePath)
        ? Path.Combine(Path.GetDirectoryName(csb.DataSource)!, "https-cert.pfx")
        : Path.IsPathRooted(https.CertificatePath) ? https.CertificatePath : Path.Combine(builder.Environment.ContentRootPath, https.CertificatePath);

    builder.WebHost.ConfigureKestrel(kestrel =>
    {
        var logger = kestrel.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger("MyWatchlist.Https");
        var cert = SelfSignedCertificate.LoadOrCreate(certPath, https.ExtraHostNames, logger);
        kestrel.ConfigureHttpsDefaults(o => o.ServerCertificate = cert);
    });
}

builder.Services.AddMyWatchlistCore();
builder.Services.AddSingleton<HomeSyncService>();
builder.Services.AddHostedService<SyncWorker>();

// Nightly database backup ("backups" next to the database unless Backup:Folder says otherwise).
builder.Services.Configure<BackupOptions>(builder.Configuration.GetSection(BackupOptions.Section));
var backupOptions = builder.Configuration.GetSection(BackupOptions.Section).Get<BackupOptions>() ?? new BackupOptions();
var backupDir = string.IsNullOrWhiteSpace(backupOptions.Folder)
    ? Path.Combine(Path.GetDirectoryName(csb.DataSource)!, "backups")
    : Path.IsPathRooted(backupOptions.Folder) ? backupOptions.Folder : Path.Combine(builder.Environment.ContentRootPath, backupOptions.Folder);
builder.Services.AddSingleton(sp => new DatabaseBackup(csb.ToString(), backupDir, backupOptions.Keep, sp.GetRequiredService<ILogger<DatabaseBackup>>()));
if (backupOptions.Enabled) builder.Services.AddHostedService<BackupWorker>();

builder.Services.AddSingleton(sp => new HostInfo
{
    IsApp = false,
    AppDownloadUrl = () => File.Exists(Path.Combine(downloadsDir, ApkName)) ? $"download/{ApkName}" : null,
    BackupSummary = () =>
    {
        if (!backupOptions.Enabled) return "off";
        var backup = sp.GetRequiredService<DatabaseBackup>();
        return backup.LastBackupTime() is { } last
            ? $"{last:dd MMM HH:mm} · {backup.List().Count} kept"
            : $"none yet (nightly at {backupOptions.Hour}:00)";
    },
});
builder.Services.AddScoped<UiState>();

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
// Friendly "not found" page for the website; the sync API keeps plain status codes.
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api"),
    web => web.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));

// Optional http:// -> https:// redirect (Https:RedirectHttp, off by default).
if (https.Enabled && https.RedirectHttp)
    app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();

// /download/MyWatchlist.apk – the Android app, for installing it on the phone via the browser.
var apkTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
apkTypes.Mappings[".apk"] = "application/vnd.android.package-archive";
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(downloadsDir),
    RequestPath = "/download",
    ContentTypeProvider = apkTypes,
});
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(Routes).Assembly); // pages from MyWatchlist.UI

app.MapSyncApi();

app.Run();

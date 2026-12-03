using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MyWatchlist.Backup;

namespace MyWatchlist.Tests;

/// <summary>Nightly database backup: a usable copy, only the newest kept.</summary>
public sealed class BackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mywatchlist-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _connectionString;

    public BackupTests()
    {
        Directory.CreateDirectory(_dir);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(_dir, "mywatchlist.db"), Pooling = false }.ToString();
        using var db = Open(_connectionString);
        db.Database.Migrate();
        db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;"); // like the server
        db.Titles.Add(new Title { TmdbId = 1, Name = "Dune", OnWatchlist = true, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
        db.SaveChanges();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static AppDbContext Open(string connectionString) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options);

    private DatabaseBackup Backup(int keep = 14) =>
        new(_connectionString, Path.Combine(_dir, "backups"), keep, NullLogger<DatabaseBackup>.Instance);

    [Fact]
    public async Task Backup_is_a_complete_usable_database()
    {
        var file = await Backup().CreateAsync();

        await using var copy = Open(new SqliteConnectionStringBuilder { DataSource = file.FullName, Pooling = false }.ToString());
        var title = await copy.Titles.SingleAsync();
        Assert.Equal("Dune", title.Name);
        Assert.True(title.OnWatchlist);
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "backups"), "*.tmp"));
    }

    [Fact]
    public async Task Only_the_newest_backups_are_kept()
    {
        var folder = Path.Combine(_dir, "backups");
        Directory.CreateDirectory(folder);
        foreach (var day in new[] { "2026-11-01", "2026-11-02", "2026-11-03" })
            File.WriteAllText(Path.Combine(folder, $"mywatchlist-{day}_0300.db"), "old");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "not a backup");

        var backup = Backup(keep: 2);
        var newest = await backup.CreateAsync();

        Assert.Equal([newest.Name, "mywatchlist-2026-11-03_0300.db"], backup.List().Select(f => f.Name));
        Assert.True(File.Exists(Path.Combine(folder, "notes.txt"))); // other files stay
        Assert.Equal(DateTime.Now.Date, backup.LastBackupTime()?.Date);
    }

    [Fact]
    public async Task Phones_notice_a_server_restored_from_a_backup()
    {
        var server = new HomeSyncService(new FileDbFactory(_connectionString), new DataChanges(), NullLogger<HomeSyncService>.Instance);
        var backup = await Backup().CreateAsync();

        // A phone syncs a change after the backup and remembers the server's newest change marker.
        await using (var db = Open(_connectionString))
        {
            var title = await db.Titles.SingleAsync();
            var change = new PersonalChange(title.TmdbId, title.MediaType, false, null, null, DateTime.UtcNow, null, null, DateTime.UtcNow);
            var res = await server.SyncPersonalAsync(new PersonalSyncRequest(0, [change]), default);
            Assert.True(res.PersonalSeqMax > 0);
            var remembered = res.PersonalSeqMax!.Value;
            Assert.False(HomeSyncService.ServerWentBack(remembered, await server.GetPersonalSeqMaxAsync()));

            // The server is restored from the earlier backup.
            SqliteConnection.ClearAllPools();
            File.Copy(backup.FullName, Path.Combine(_dir, "mywatchlist.db"), overwrite: true);
            File.Delete(Path.Combine(_dir, "mywatchlist.db-wal"));
            File.Delete(Path.Combine(_dir, "mywatchlist.db-shm"));

            Assert.True(HomeSyncService.ServerWentBack(remembered, await server.GetPersonalSeqMaxAsync()));
        }
    }

    [Theory]
    [InlineData(0, 5L, false)]    // never synced
    [InlineData(5, null, false)]  // server too old to tell
    [InlineData(5, 0L, true)]     // restored to before any personal data
    [InlineData(5, 5L, false)]
    [InlineData(5, 9L, false)]    // others changed things meanwhile
    [InlineData(9, 5L, true)]     // went back in time
    public void Server_went_back(long remembered, long? server, bool expected) =>
        Assert.Equal(expected, HomeSyncService.ServerWentBack(remembered, server));

    private sealed class FileDbFactory(string connectionString) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => Open(connectionString);
    }

    [Theory]
    [InlineData("2026-12-03 01:00", 3, 2)]  // later tonight
    [InlineData("2026-12-03 03:00", 3, 24)] // just ran: tomorrow
    [InlineData("2026-12-03 15:30", 3, 11.5)]
    public void Next_run_is_at_the_configured_hour(string now, int hour, double hoursAhead)
    {
        Assert.Equal(TimeSpan.FromHours(hoursAhead), BackupWorker.UntilNext(DateTime.Parse(now), hour));
    }
}

using System.Globalization;
using Microsoft.Data.Sqlite;

namespace MyWatchlist.Backup;

/// <summary>
/// Copies the SQLite database into a backup folder with SQLite's own backup API – a consistent copy even
/// while the server writes – and keeps only the newest <see cref="Keep"/> copies.
/// </summary>
public sealed class DatabaseBackup(string connectionString, string folder, int keep, ILogger<DatabaseBackup> logger)
{
    private const string Prefix = "mywatchlist-";
    private const string Extension = ".db";
    private const string TimeFormat = "yyyy-MM-dd_HHmm";
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Folder => folder;
    public int Keep => Math.Max(1, keep);

    /// <summary>Makes a backup now and removes the oldest beyond <see cref="Keep"/>. Returns the new file.</summary>
    public async Task<FileInfo> CreateAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            return await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                var now = DateTime.Now;
                var target = Path.Combine(folder, Prefix + now.ToString(TimeFormat, CultureInfo.InvariantCulture) + Extension);
                var temp = target + ".tmp";

                using (var source = new SqliteConnection(connectionString))
                // No pooling: the file must be closed right away, so it can be renamed (Windows).
                using (var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp, Pooling = false }.ToString()))
                {
                    source.Open();
                    dest.Open();
                    source.BackupDatabase(dest);
                }
                File.Move(temp, target, overwrite: true); // a half-written copy never looks like a backup

                Prune();
                var file = new FileInfo(target);
                logger.LogInformation("Database backup written: {File} ({Size:N0} KB)", file.FullName, file.Length / 1024);
                return file;
            }, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Backups, newest first.</summary>
    public List<FileInfo> List() =>
        !Directory.Exists(folder) ? [] :
        new DirectoryInfo(folder).GetFiles(Prefix + "*" + Extension)
            .OrderByDescending(f => f.Name, StringComparer.Ordinal) // the name holds the time
            .ToList();

    /// <summary>When the newest backup was made (from its file name), or null.</summary>
    public DateTime? LastBackupTime() =>
        List().Select(f => TryParseTime(f.Name)).FirstOrDefault(t => t is not null);

    private void Prune()
    {
        foreach (var old in List().Skip(Keep))
        {
            try { old.Delete(); }
            catch (IOException ex) { logger.LogWarning("Could not delete old backup {File}: {Message}", old.Name, ex.Message); }
        }
        foreach (var leftover in new DirectoryInfo(folder).GetFiles(Prefix + "*" + Extension + ".tmp"))
            try { leftover.Delete(); } catch (IOException) { }
    }

    private static DateTime? TryParseTime(string fileName) =>
        DateTime.TryParseExact(fileName[Prefix.Length..^Extension.Length], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t : null;
}

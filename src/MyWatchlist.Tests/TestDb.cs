using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MyWatchlist.Tests;

/// <summary>A fresh SQLite database in memory with the real migrations, plus helpers to add titles.</summary>
public sealed class TestDb : IDbContextFactory<AppDbContext>, IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private int _nextTmdbId = 1000;

    public TestDb()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        using var db = CreateDbContext();
        db.Database.Migrate();
    }

    public AppDbContext CreateDbContext() => new(_options);

    /// <summary>
    /// Adds a title with a poster and votes (so "hide obscure" keeps it), available on the given services
    /// as part of their first catalog (not "new on the service") unless <paramref name="newOnService"/>.
    /// </summary>
    public Title Add(string name, MediaType type = MediaType.Movie, string[]? on = null, Action<Title>? setup = null,
        bool newOnService = false, string genreIds = ",")
    {
        var now = DateTime.UtcNow;
        var title = new Title
        {
            TmdbId = _nextTmdbId++,
            MediaType = type,
            Name = name,
            PosterPath = "/poster.jpg",
            VoteCount = 100,
            VoteAverage = 7,
            Popularity = 10,
            ReleaseDate = new DateOnly(2015, 1, 1),
            GenreIds = genreIds,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        foreach (var key in on ?? ["prime"])
            title.Availabilities.Add(new Availability
            {
                ProviderKey = key,
                FirstSeenAtUtc = newOnService ? now.AddDays(-1) : now.AddDays(-200),
                LastSeenAtUtc = now,
                IsBaseline = !newOnService,
            });
        setup?.Invoke(title);

        using var db = CreateDbContext();
        db.Titles.Add(title);
        db.SaveChanges();
        return title;
    }

    public Title Get(int id)
    {
        using var db = CreateDbContext();
        return db.Titles.AsNoTracking().Single(t => t.Id == id);
    }

    public void Dispose() => _connection.Dispose();
}

/// <summary>Fixed options for services that take an <see cref="IOptionsMonitor{T}"/>.</summary>
public sealed class FixedOptions<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue => value;
    public T Get(string? name) => value;
    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

public static class TestCatalog
{
    public static CatalogOptions Options() => new()
    {
        WhatsNewDays = 90,
        NewArrivalDays = 30,
        StaleAfterDays = 30,
        Providers =
        [
            new ProviderOptions { Key = "prime", Name = "Prime Video", Subscribed = true },
            new ProviderOptions { Key = "hbo", Name = "HBO Max", Subscribed = true },
            new ProviderOptions { Key = "netflix", Name = "Netflix" },
        ],
    };

    public static CatalogService Service(TestDb db, DataChanges? changes = null) =>
        new(db, new FixedOptions<CatalogOptions>(Options()), changes ?? new DataChanges());
}

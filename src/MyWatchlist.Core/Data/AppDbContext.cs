using Microsoft.EntityFrameworkCore;

namespace MyWatchlist.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Title> Titles => Set<Title>();
    public DbSet<Availability> Availabilities => Set<Availability>();
    public DbSet<Genre> Genres => Set<Genre>();
    public DbSet<SyncRun> SyncRuns => Set<SyncRun>();
    public DbSet<SharedSetting> SharedSettings => Set<SharedSetting>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Title>(e =>
        {
            e.HasIndex(t => new { t.TmdbId, t.MediaType }).IsUnique();
            e.HasIndex(t => t.ReleaseDate);
            e.HasIndex(t => t.Popularity);
            e.HasIndex(t => t.SeenAtUtc);
            e.HasIndex(t => t.PersonalSeq);
            e.HasIndex(t => t.UpdatedAtUtc);
            e.Property(t => t.Name).HasMaxLength(500);
            e.Property(t => t.GenreIds).HasMaxLength(200);
        });

        b.Entity<Availability>(e =>
        {
            e.HasIndex(a => new { a.TitleId, a.ProviderKey }).IsUnique();
            e.HasIndex(a => new { a.ProviderKey, a.FirstSeenAtUtc });
            e.Property(a => a.ProviderKey).HasMaxLength(50);
            e.HasOne(a => a.Title).WithMany(t => t.Availabilities).HasForeignKey(a => a.TitleId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Genre>(e =>
        {
            e.HasKey(g => new { g.Id, g.MediaType });
            e.Property(g => g.Id).ValueGeneratedNever();
        });

        b.Entity<SyncRun>(e => e.HasIndex(r => new { r.ProviderKey, r.StartedAtUtc }));

        b.Entity<SharedSetting>(e =>
        {
            e.HasKey(s => s.Key);
            e.Property(s => s.Key).HasMaxLength(100);
            e.Property(s => s.Value).HasMaxLength(2000);
            e.HasIndex(s => s.Seq);
        });
    }
}

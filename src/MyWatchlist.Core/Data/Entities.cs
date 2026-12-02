namespace MyWatchlist.Data;

public enum MediaType
{
    Movie = 0,
    Tv = 1,
}

/// <summary>A movie or TV series as known from TMDB, plus your personal state (seen, rating, watchlist).</summary>
public class Title
{
    public int Id { get; set; }
    public int TmdbId { get; set; }
    public MediaType MediaType { get; set; }

    public string Name { get; set; } = "";
    public string? OriginalName { get; set; }
    public string? OriginalLanguage { get; set; }
    public string? Overview { get; set; }
    public string? PosterPath { get; set; }
    public string? BackdropPath { get; set; }

    /// <summary>Movie: primary release date. TV: first air date.</summary>
    public DateOnly? ReleaseDate { get; set; }

    public double VoteAverage { get; set; }
    public int VoteCount { get; set; }
    public double Popularity { get; set; }

    /// <summary>Comma-wrapped TMDB genre ids, e.g. ",18,35," (cheap LIKE filtering in SQLite).</summary>
    public string GenreIds { get; set; } = ",";

    /// <summary>Last time this series showed up in the "episodes aired recently" feed.</summary>
    public DateTime? LastAiringSeenAtUtc { get; set; }

    // --- seasons (series you have seen; from TMDB, see SeasonService) ---
    /// <summary>Number of the newest season that has started airing.</summary>
    public int? LatestSeason { get; set; }
    /// <summary>When that season started (UTC midnight of its air date).</summary>
    public DateTime? LatestSeasonStartUtc { get; set; }
    public DateTime? SeasonsCheckedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    // --- personal state ---
    public bool OnWatchlist { get; set; }
    public DateTime? SeenAtUtc { get; set; }
    /// <summary>Your own rating, 1..10. Null = not rated.</summary>
    public int? MyRating { get; set; }
    /// <summary>
    /// Series: seen up to this season. Null with <see cref="SeenAtUtc"/> set = every season that had
    /// started when you marked it seen.
    /// </summary>
    public int? SeenSeasons { get; set; }

    /// <summary>When watchlist/seen/rating last changed (on whichever device). Newest wins when syncing.</summary>
    public DateTime? PersonalUpdatedAtUtc { get; set; }

    // When each part of the personal data last changed, so two devices changing different parts
    // (one rates, the other adds to the watchlist) both keep their change. Null = use PersonalUpdatedAtUtc.
    public DateTime? WatchlistUpdatedAtUtc { get; set; }
    /// <summary>For <see cref="SeenAtUtc"/> and <see cref="SeenSeasons"/>.</summary>
    public DateTime? SeenUpdatedAtUtc { get; set; }
    public DateTime? RatingUpdatedAtUtc { get; set; }

    /// <summary>
    /// Change marker for syncing personal data: set (UTC ticks) whenever the personal data changes in this database.
    /// Clients ask the server for "everything with PersonalSeq greater than my cursor".
    /// </summary>
    public long PersonalSeq { get; set; }

    public List<Availability> Availabilities { get; set; } = [];
}

/// <summary>"Title X was seen on provider Y" – tracks first/last time our sync saw it there.</summary>
public class Availability
{
    public int Id { get; set; }
    public int TitleId { get; set; }
    public Title Title { get; set; } = null!;

    /// <summary>Key from configuration, e.g. "prime" or "hbo".</summary>
    public string ProviderKey { get; set; } = "";

    public DateTime FirstSeenAtUtc { get; set; }
    public DateTime LastSeenAtUtc { get; set; }

    /// <summary>True if discovered during the very first sync of this provider (so it is not "new on the service").</summary>
    public bool IsBaseline { get; set; }
}

/// <summary>
/// A household-wide setting, shared by all devices through the home sync (newest wins) –
/// e.g. which streaming services you subscribe to.
/// </summary>
public class SharedSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; }
    /// <summary>Change marker like <see cref="Title.PersonalSeq"/>.</summary>
    public long Seq { get; set; }
}

public class Genre
{
    public int Id { get; set; }
    public MediaType MediaType { get; set; }
    public string Name { get; set; } = "";
}

public class SyncRun
{
    public int Id { get; set; }
    public string ProviderKey { get; set; } = "";
    public DateTime StartedAtUtc { get; set; }
    public DateTime? FinishedAtUtc { get; set; }
    public bool Succeeded { get; set; }
    public bool WasBaseline { get; set; }
    public int ItemsSeen { get; set; }
    public int NewItems { get; set; }
    public int RequestCount { get; set; }
    public string? Error { get; set; }
}

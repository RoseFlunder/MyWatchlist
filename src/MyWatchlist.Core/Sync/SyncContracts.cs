using System.Text.Json;
using System.Text.Json.Serialization;
using MyWatchlist.Data;

namespace MyWatchlist.Sync;

/// <summary>JSON settings matching the server's sync API (camelCase, enums as strings).</summary>
public static class SyncJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };
}

/// <summary>
/// Version of the sync data format. Bump it when a synced field is added that an older app or server
/// would reset (by syncing the title back without it). App and server only sync on the same version.
/// 1 = first version, 2 = shared settings ("My services") and seen seasons,
/// 3 = per-part timestamps in <see cref="PersonalChange"/> (watchlist / seen / rating merge separately).
/// </summary>
public static class SyncProtocol
{
    public const int Version = 3;
    /// <summary>Request header with the app's version; the server refuses personal sync from older apps.</summary>
    public const string Header = "X-Sync-Protocol";
}

// Data exchanged between the Android app and the home server (/api/sync/*).
// Titles are identified by (TmdbId, MediaType) – database ids differ between devices.

/// <summary>GET /api/sync/info – what the app needs to know about the server.</summary>
public sealed record SyncInfo(
    string Server,
    DateTime ServerTimeUtc,
    string Region,
    string Language,
    string? TmdbApiKey,
    List<ProviderOptions> Providers,
    /// <summary><see cref="SyncProtocol.Version"/> of the server (servers from before it existed: 1).</summary>
    int ProtocolVersion = 1,
    /// <summary>
    /// Change marker of the newest personal data on the server (0 = none yet, null = server too old to say).
    /// If it is lower than at the app's last sync, the server went back in time (restored from a backup) and
    /// the app sends everything again.
    /// </summary>
    long? PersonalSeqMax = null);

/// <summary>Catalog data of a title (from TMDB).</summary>
public sealed record TitleSnapshot(
    int TmdbId,
    MediaType MediaType,
    string Name,
    string? OriginalName,
    string? OriginalLanguage,
    string? Overview,
    string? PosterPath,
    string? BackdropPath,
    DateOnly? ReleaseDate,
    double VoteAverage,
    int VoteCount,
    double Popularity,
    string GenreIds)
{
    public static TitleSnapshot From(Title t) => new(t.TmdbId, t.MediaType, t.Name, t.OriginalName, t.OriginalLanguage,
        t.Overview, t.PosterPath, t.BackdropPath, t.ReleaseDate, t.VoteAverage, t.VoteCount, t.Popularity, t.GenreIds);

    public void ApplyTo(Title t)
    {
        t.Name = Name;
        t.OriginalName = OriginalName;
        t.OriginalLanguage = OriginalLanguage;
        t.Overview = Overview;
        t.PosterPath = PosterPath;
        t.BackdropPath = BackdropPath;
        t.ReleaseDate = ReleaseDate;
        t.VoteAverage = VoteAverage;
        t.VoteCount = VoteCount;
        t.Popularity = Popularity;
        t.GenreIds = GenreIds;
    }
}

/// <summary>Personal state of one title. <see cref="Title"/> lets the receiver create titles it doesn't know yet.</summary>
public sealed record PersonalChange(
    int TmdbId,
    MediaType MediaType,
    bool OnWatchlist,
    DateTime? SeenAtUtc,
    int? MyRating,
    DateTime UpdatedAtUtc,
    TitleSnapshot? Title,
    /// <summary>Series: seen up to this season (null = all seasons that had started when marked seen).</summary>
    int? SeenSeasons = null,
    // When each part changed; null = UpdatedAtUtc. Each part is merged on its own ("newest wins").
    DateTime? WatchlistUpdatedAtUtc = null,
    DateTime? SeenUpdatedAtUtc = null,
    DateTime? RatingUpdatedAtUtc = null);

/// <summary>GET /api/sync/changes?known=… – the server's change version (long-polled by the app while open).</summary>
public sealed record SyncChanges(long Version);

/// <summary>A household setting (e.g. "my-services"); newest wins.</summary>
public sealed record SettingChange(string Key, string Value, DateTime UpdatedAtUtc);

/// <summary>POST /api/sync/personal – the app's changes plus the cursor from its last sync (0 = first sync).</summary>
/// <remarks><c>Settings</c> is optional, so older apps and servers keep working without it.</remarks>
public sealed record PersonalSyncRequest(long Since, List<PersonalChange> Changes, List<SettingChange>? Settings = null);

/// <summary>Server changes since the request's cursor, and the cursor to send next time.</summary>
public sealed record PersonalSyncResponse(long Cursor, int Applied, int Ignored, List<PersonalChange> Changes, List<SettingChange>? Settings = null,
    /// <summary>See <see cref="SyncInfo.PersonalSeqMax"/>, after this sync.</summary>
    long? PersonalSeqMax = null);

public sealed record AvailabilityDto(string ProviderKey, DateTime FirstSeenAtUtc, DateTime LastSeenAtUtc, bool IsBaseline);

public sealed record CatalogTitle(TitleSnapshot Title, DateTime? LastAiringSeenAtUtc, List<AvailabilityDto> Availabilities,
    int? LatestSeason = null, DateTime? LatestSeasonStartUtc = null);

public sealed record GenreDto(int Id, MediaType MediaType, string Name);

/// <summary>
/// GET /api/sync/catalog – titles changed since a cursor, in pages. Pass <see cref="NextSince"/> and
/// <see cref="NextAfterId"/> back while <see cref="HasMore"/> is true.
/// </summary>
public sealed record CatalogSyncResponse(
    List<CatalogTitle> Titles,
    List<GenreDto> Genres,
    DateTime NextSince,
    int NextAfterId,
    bool HasMore);

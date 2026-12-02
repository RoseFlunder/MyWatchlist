using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using MyWatchlist.Data;

namespace MyWatchlist.Tmdb;

public sealed class TmdbClient(IHttpClientFactory httpFactory, IOptionsMonitor<TmdbOptions> options, ILogger<TmdbClient> logger)
{
    public const string HttpClientName = "tmdb";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.CurrentValue.ApiKey);
    public TmdbOptions Options => options.CurrentValue;

    public Task<DiscoverResponse> DiscoverAsync(MediaType type, IReadOnlyDictionary<string, string> query, int page, CancellationToken ct)
    {
        var q = new Dictionary<string, string>(query)
        {
            ["page"] = page.ToString(),
            ["language"] = Options.Language,
            ["watch_region"] = Options.Region,
            ["include_adult"] = "false",
        };
        return GetAsync<DiscoverResponse>(type == MediaType.Movie ? "discover/movie" : "discover/tv", q, ct);
    }

    /// <summary>Searches movies, series and people by name.</summary>
    public Task<SearchResponse> SearchMultiAsync(string query, int page, CancellationToken ct) =>
        GetAsync<SearchResponse>("search/multi", new Dictionary<string, string>
        {
            ["query"] = query,
            ["page"] = page.ToString(),
            ["language"] = Options.Language,
            ["include_adult"] = "false",
        }, ct);

    /// <summary>All movies and series a person played in or worked on.</summary>
    public Task<PersonCreditsResponse> GetPersonCreditsAsync(int personId, CancellationToken ct) =>
        GetAsync<PersonCreditsResponse>($"person/{personId}/combined_credits", new Dictionary<string, string>
        {
            ["language"] = Options.Language,
        }, ct);

    /// <summary>Series details – used for its seasons.</summary>
    public Task<TvDetails> GetTvDetailsAsync(int tmdbId, CancellationToken ct) =>
        GetAsync<TvDetails>($"tv/{tmdbId}", new Dictionary<string, string> { ["language"] = Options.Language }, ct);

    /// <summary>Where a title can be streamed, rented or bought, per country (data by JustWatch).</summary>
    public Task<WatchProvidersResponse> GetWatchProvidersAsync(MediaType type, int tmdbId, CancellationToken ct) =>
        GetAsync<WatchProvidersResponse>($"{(type == MediaType.Movie ? "movie" : "tv")}/{tmdbId}/watch/providers", [], ct);

    public async Task<IReadOnlyList<TmdbGenre>> GetGenresAsync(MediaType type, CancellationToken ct)
    {
        var res = await GetAsync<GenreListResponse>(type == MediaType.Movie ? "genre/movie/list" : "genre/tv/list",
            new Dictionary<string, string> { ["language"] = Options.Language }, ct);
        return res.Genres;
    }

    private async Task<T> GetAsync<T>(string path, Dictionary<string, string> query, CancellationToken ct)
    {
        var key = Options.ApiKey.Trim();
        var useBearer = key.StartsWith("eyJ", StringComparison.Ordinal);
        if (!useBearer) query["api_key"] = key;

        var url = path + "?" + string.Join("&", query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        var http = httpFactory.CreateClient(HttpClientName);

        for (var attempt = 1; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (useBearer) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

            using var res = await http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.TooManyRequests && attempt < 5)
            {
                var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 * attempt);
                logger.LogWarning("TMDB rate limit hit, waiting {Wait}", wait);
                await Task.Delay(wait, ct);
                continue;
            }

            if (!res.IsSuccessStatusCode)
            {
                var body = await res.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException($"TMDB {path} failed: {(int)res.StatusCode} {body}", null, res.StatusCode);
            }

            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            return (await JsonSerializer.DeserializeAsync<T>(stream, Json, ct))!;
        }
    }
}

public sealed class DiscoverResponse
{
    public int Page { get; set; }
    public int TotalPages { get; set; }
    public int TotalResults { get; set; }
    public List<DiscoverItem> Results { get; set; } = [];
}

public sealed class DiscoverItem
{
    public int Id { get; set; }
    public string? Title { get; set; }          // movie
    public string? OriginalTitle { get; set; }  // movie
    public string? Name { get; set; }           // tv
    public string? OriginalName { get; set; }   // tv
    public string? ReleaseDate { get; set; }    // movie, may be ""
    public string? FirstAirDate { get; set; }   // tv, may be ""
    public string? Overview { get; set; }
    public string? PosterPath { get; set; }
    public string? BackdropPath { get; set; }
    public string? OriginalLanguage { get; set; }
    public double VoteAverage { get; set; }
    public int VoteCount { get; set; }
    public double Popularity { get; set; }
    public List<int> GenreIds { get; set; } = [];
    /// <summary>Only in search results and credits: "movie", "tv" or "person".</summary>
    public string? MediaType { get; set; }

    // People (media_type "person") in search results
    public string? ProfilePath { get; set; }
    public string? KnownForDepartment { get; set; }
    public List<DiscoverItem> KnownFor { get; set; } = [];

    // Person credits
    public string? Character { get; set; }
    public string? Job { get; set; }
    /// <summary>TV credits: in how many episodes.</summary>
    public int? EpisodeCount { get; set; }

    [JsonIgnore] public string DisplayName => Title ?? Name ?? "(untitled)";
    [JsonIgnore] public string? DisplayOriginalName => OriginalTitle ?? OriginalName;

    [JsonIgnore]
    public DateOnly? ParsedDate =>
        DateOnly.TryParseExact(ReleaseDate ?? FirstAirDate, "yyyy-MM-dd", out var d) ? d : null;
}

public sealed class SearchResponse
{
    public int Page { get; set; }
    public int TotalPages { get; set; }
    public int TotalResults { get; set; }
    public List<DiscoverItem> Results { get; set; } = [];
}

public sealed class TvDetails
{
    public int NumberOfSeasons { get; set; }
    public List<TvSeason> Seasons { get; set; } = [];
}

public sealed class TvSeason
{
    public int SeasonNumber { get; set; }
    /// <summary>Premiere date "yyyy-MM-dd"; null or "" if not announced.</summary>
    public string? AirDate { get; set; }
    public int EpisodeCount { get; set; }
}

public sealed class PersonCreditsResponse
{
    public List<DiscoverItem> Cast { get; set; } = [];
    public List<DiscoverItem> Crew { get; set; } = [];
}

public sealed class WatchProvidersResponse
{
    /// <summary>Keyed by country code, e.g. "DE".</summary>
    public Dictionary<string, WatchProviderRegion> Results { get; set; } = [];
}

public sealed class WatchProviderRegion
{
    /// <summary>TMDB's "where to watch" page for this title and country.</summary>
    public string? Link { get; set; }
    public List<WatchProvider> Flatrate { get; set; } = [];
    public List<WatchProvider> Free { get; set; } = [];
    public List<WatchProvider> Ads { get; set; } = [];
    public List<WatchProvider> Rent { get; set; } = [];
    public List<WatchProvider> Buy { get; set; } = [];
}

public sealed class WatchProvider
{
    public int ProviderId { get; set; }
    public string ProviderName { get; set; } = "";
    public string? LogoPath { get; set; }
    public int DisplayPriority { get; set; }
}

public sealed class GenreListResponse
{
    public List<TmdbGenre> Genres { get; set; } = [];
}

public sealed record TmdbGenre(int Id, string Name);

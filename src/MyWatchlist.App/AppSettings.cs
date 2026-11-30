using Microsoft.Extensions.Options;

namespace MyWatchlist.App;

/// <summary>User settings of the app, stored in Android's preferences (survive app updates).</summary>
public sealed class AppSettings
{
    private const string KeyTmdbApiKey = "tmdb.apiKey";
    private const string KeyRegion = "tmdb.region";
    private const string KeyLanguage = "tmdb.language";

    public string TmdbApiKey
    {
        get => Preferences.Default.Get(KeyTmdbApiKey, "");
        set => Preferences.Default.Set(KeyTmdbApiKey, value?.Trim() ?? "");
    }

    public string Region
    {
        get => Preferences.Default.Get(KeyRegion, "DE");
        set => Preferences.Default.Set(KeyRegion, string.IsNullOrWhiteSpace(value) ? "DE" : value.Trim().ToUpperInvariant());
    }

    public string Language
    {
        get => Preferences.Default.Get(KeyLanguage, "en-US");
        set => Preferences.Default.Set(KeyLanguage, string.IsNullOrWhiteSpace(value) ? "en-US" : value.Trim());
    }
}

/// <summary>Feeds the shared TMDB client with the current app settings (always the latest values).</summary>
public sealed class AppTmdbOptions(AppSettings settings) : IOptionsMonitor<TmdbOptions>
{
    public TmdbOptions CurrentValue => new()
    {
        ApiKey = settings.TmdbApiKey,
        Region = settings.Region,
        Language = settings.Language,
    };

    public TmdbOptions Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<TmdbOptions, string?> listener) => null;
}

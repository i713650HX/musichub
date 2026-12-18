using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

/// <summary>
/// Product brand for UI and documentation only. Data paths stay at YoMusicPlayer for compatibility.
/// </summary>
public static class AppBrand
{
    public const string Name = "MusicHub";
    public const string DataDirectory = "YoMusicPlayer";
    public const int StateSchemaVersion = 2;
}

public sealed class SearchConfig
{
    public int CacheTtlSeconds { get; set; } = 300;
    public int MaxCacheEntries { get; set; } = 64;
    public int MaxPageSize { get; set; } = 50;
    public int Concurrency { get; set; } = 3;
    public bool FilterPaywalled { get; set; } = true;
}

public sealed class OnlineAudioConfig
{
    public bool PreferDirectAudio { get; set; } = true;
    public long MaxVideoBytes { get; set; } = 500L * 1024L * 1024L;
    public int ExtractTimeoutSeconds { get; set; } = 300;
    public bool DeleteTempAfterPlay { get; set; } = true;
}

public sealed class CoverConfig
{
    public bool Enabled { get; set; } = true;
    public long MaxBytes { get; set; } = 2L * 1024L * 1024L;
    public int CacheDays { get; set; } = 30;
}

public sealed class UiConfig
{
    public string LastTab { get; set; } = "Library";
    public bool ShowPaywalledInfo { get; set; } = true;
    // "Light" or "Dark". Brand accent stays cyan-blue in both.
    public string ThemeMode { get; set; } = "Light";
}

public sealed class OnlineSearchPage
{
    public string Keyword { get; set; } = "";
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public int TotalCount { get; set; }
    public bool HasMore { get; set; }
    public IReadOnlyList<SearchResultItem> Items { get; set; } = Array.Empty<SearchResultItem>();
    public int FilteredPaywallCount { get; set; }
    public DateTimeOffset CachedAt { get; set; }
}

public sealed class PlayLaunchResult
{
    public string TrackId { get; set; } = "";
    public bool FromVideo { get; set; }
    public string Message { get; set; } = "";
}

public sealed class OnlineSearchStateChangedEventArgs : EventArgs
{
    public string Kind { get; set; } = "";
    public string? Keyword { get; set; }
    public string? PluginId { get; set; }
    public string? Message { get; set; }
}

public static class OnlineSearchStates
{
    public const string Searching = "Searching";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string CacheCleared = "CacheCleared";
    public const string PluginChanged = "PluginChanged";
}

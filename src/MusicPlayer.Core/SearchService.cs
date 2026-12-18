namespace MusicPlayer.Core;

/// <summary>
/// Keyword filter only. Debouncing is the UI layer's responsibility.
/// </summary>
public static class SearchService
{
    public static IReadOnlyList<Track> Query(IEnumerable<Track>? tracks, string? keyword, bool favoritesOnly)
    {
        if (tracks == null)
        {
            return Array.Empty<Track>();
        }

        IEnumerable<Track> result = favoritesOnly
            ? tracks.Where(track => track != null && track.IsFavorite)
            : tracks.Where(track => track != null);

        if (string.IsNullOrWhiteSpace(keyword))
        {
            return result.ToList();
        }

        string key = keyword.Trim();
        return result
            .Where(track =>
                Contains(track.Title, key)
                || Contains(track.Artist, key)
                || Contains(track.Album, key)
                || Contains(track.FileName, key))
            .ToList();
    }

    private static bool Contains(string? value, string key)
    {
        return !string.IsNullOrEmpty(value)
            && value.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

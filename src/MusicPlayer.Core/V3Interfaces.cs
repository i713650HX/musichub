using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

public interface IOnlineSearchService
{
    event EventHandler<OnlineSearchStateChangedEventArgs>? StateChanged;

    Task<OnlineSearchPage> SearchAsync(string keyword, int page, CancellationToken ct);

    // v3.1: discovery modes ("ranking" / "popular") reuse the same plug-in pipeline.
    Task<OnlineSearchPage> SearchAsync(string keyword, int page, string sort, CancellationToken ct);

    Task<PlayInfo?> GetPlayInfoAsync(string itemId, CancellationToken ct);

    Task<PlayLaunchResult> PlayResultAsync(SearchResultItem item, CancellationToken ct);

    Task<string> DownloadResultAsync(SearchResultItem item, string targetDirectory, CancellationToken ct);

    void Cancel();

    void ClearCache();
}

public interface ICoverCache
{
    Task<string?> GetCoverPathAsync(string coverUrl, CancellationToken ct);

    void Clear();
}

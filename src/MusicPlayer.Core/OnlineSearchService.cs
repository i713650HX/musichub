using System.Collections.Concurrent;
using System.Linq;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

/// <summary>
/// v3 online search/playback orchestration. Plug-ins only describe fetches; all network
/// I/O goes through INetworkGateway and every host is checked against both allow lists.
/// </summary>
public sealed class OnlineSearchService : IOnlineSearchService
{
    private const int MaxPages = 10;
    private const int MaxPageSize = 30;

    private readonly object _gate = new object();
    private readonly IPluginManager _plugins;
    private readonly INetworkGateway _gateway;
    private readonly IConfigStore _config;
    private readonly IOnlinePlaybackService _online;
    private readonly IEphemeralTrackSink _sink;
    private readonly IQueueService _queue;
    private readonly IPlaybackEngine _playback;
    private readonly IFFmpegRuntime _ffmpeg;
    private readonly IDownloadService _downloads;
    private readonly OnlineSearchCache _cache;
    private readonly SemaphoreSlim _searchSlots;
    private CancellationTokenSource? _active;
    private readonly Dictionary<string, string> _activeAudioPaths =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _searchHistory = new List<string>();

    public OnlineSearchService(
        IPluginManager plugins,
        INetworkGateway gateway,
        IConfigStore config,
        IOnlinePlaybackService online,
        IEphemeralTrackSink sink,
        IQueueService queue,
        IPlaybackEngine playback,
        IFFmpegRuntime ffmpeg,
        IDownloadService downloads)
    {
        _plugins = plugins ?? throw new ArgumentNullException(nameof(plugins));
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _online = online ?? throw new ArgumentNullException(nameof(online));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _playback = playback ?? throw new ArgumentNullException(nameof(playback));
        _ffmpeg = ffmpeg ?? throw new ArgumentNullException(nameof(ffmpeg));
        _downloads = downloads ?? throw new ArgumentNullException(nameof(downloads));
        _cache = new OnlineSearchCache(
            _config.Load().Search.MaxCacheEntries,
            _config.Load().Search.CacheTtlSeconds);
        _searchSlots = new SemaphoreSlim(Math.Max(1, _config.Load().Search.Concurrency));
        _plugins.StateChanged += OnPluginStateChanged;
    }

    public event EventHandler<OnlineSearchStateChangedEventArgs>? StateChanged;

    public Task<OnlineSearchPage> SearchAsync(string keyword, int page, CancellationToken ct)
        => SearchAsync(keyword, page, "", ct);

    public async Task<OnlineSearchPage> SearchAsync(string keyword, int page, string sort, CancellationToken ct)
    {
        AppConfig config = _config.Load();
        if (!config.ComplianceAcknowledged.Online)
        {
            throw new InvalidOperationException("在线搜索需先在设置中确认合规声明。");
        }

        int effectivePage = Math.Clamp(page < 1 ? 1 : page, 1, MaxPages);
        int pageSize = Math.Clamp(config.Search.MaxPageSize, 1, MaxPageSize);
        string normalized = string.IsNullOrWhiteSpace(keyword) ? "" : keyword.Trim().ToLowerInvariant();
        string key = BuildCacheKey(normalized + "|" + (sort ?? ""), effectivePage, config.SelectedPluginIds);

        if (_cache.TryGet(key, out OnlineSearchPage? cached))
        {
            return cached!;
        }

        if (_cache.IsNegative(key))
        {
            return EmptyPage(normalized, effectivePage, pageSize);
        }

        Raise(OnlineSearchStates.Searching, normalized, "", "");
        var descriptors = _plugins.EnabledSearchPlugins();
        if (config.SelectedPluginIds.Count > 0)
        {
            descriptors = descriptors
                .Where(d => config.SelectedPluginIds.Any(id =>
                    string.Equals(id, d.Id, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        if (descriptors.Count == 0)
        {
            throw new InvalidOperationException("没有已启用的搜索插件，请先在设置中启用。");
        }

        var collected = new ConcurrentBag<SearchResultItem>();
        int filtered = 0;
        await Task.WhenAll(descriptors.Select(async descriptor =>
        {
            await _searchSlots.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var query = new SearchQuery
                {
                    Keyword = keyword ?? "",
                    Page = effectivePage,
                    PageSize = pageSize,
                    Sort = sort ?? ""
                };
                var request = new PluginRpcRequest
                {
                    Method = "search_request",
                    Query = query
                };
                PluginRpcResponse requestResponse = await _plugins
                    .InvokeAsync(descriptor.Id, request, ct).ConfigureAwait(false);
                if (!requestResponse.Ok || requestResponse.FetchRequest == null)
                {
                    return;
                }

                FetchResult fetched = await FetchWithPolicyAsync(
                    requestResponse.FetchRequest, descriptor.AllowedHosts, ct).ConfigureAwait(false);
                var parseRequest = new PluginRpcRequest
                {
                    Method = "search_parse",
                    Query = query,
                    FetchResult = fetched
                };
                PluginRpcResponse parseResponse = await _plugins
                    .InvokeAsync(descriptor.Id, parseRequest, ct).ConfigureAwait(false);
                if (!parseResponse.Ok || parseResponse.Page == null)
                {
                    return;
                }

                foreach (SearchResultItem item in parseResponse.Page.Items)
                {
                    if (IsAllowed(item, config.Search.FilterPaywalled))
                    {
                        collected.Add(item);
                    }
                    else
                    {
                        Interlocked.Increment(ref filtered);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // Per-plugin failure is isolated and counted by PluginManager.
            }
            finally
            {
                _searchSlots.Release();
            }
        })).ConfigureAwait(false);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<SearchResultItem> items = collected
            .Where(item => seen.Add((item.Site ?? "") + "|" + (item.Id ?? "")))
            .Take(pageSize)
            .ToList();

        var result = new OnlineSearchPage
        {
            Keyword = keyword ?? "",
            Page = effectivePage,
            PageSize = pageSize,
            Items = items,
            TotalCount = items.Count,
            HasMore = items.Count >= pageSize && effectivePage < MaxPages,
            FilteredPaywallCount = filtered,
            CachedAt = DateTimeOffset.Now
        };

        if (items.Count == 0)
        {
            _cache.MarkNegative(key);
        }
        else
        {
            _cache.Put(key, result);
            RememberKeyword(keyword);
        }

        Raise(OnlineSearchStates.Completed, normalized, "", "");
        return result;
    }

    public async Task<PlayInfo?> GetPlayInfoAsync(string itemId, CancellationToken ct)
    {
        (PluginDescriptor descriptor, SearchResultItem item)? located = LocateItem(itemId);
        if (located == null)
        {
            return null;
        }

        return await GetPlayInfoCoreAsync(located.Value.descriptor, located.Value.item, ct)
            .ConfigureAwait(false);
    }

    public async Task<PlayLaunchResult> PlayResultAsync(SearchResultItem item, CancellationToken ct)
    {
        if (item == null || !item.IsPlayable)
        {
            return new PlayLaunchResult { Message = "该结果不可播放。" };
        }

        PluginDescriptor? descriptor = _plugins.EnabledSearchPlugins()
            .FirstOrDefault(p => string.Equals(p.Id, item.PluginId, StringComparison.OrdinalIgnoreCase));
        if (descriptor == null)
        {
            return new PlayLaunchResult { Message = "对应插件尚未启用。" };
        }

        _active?.Cancel();
        _active = CancellationTokenSource.CreateLinkedTokenSource(ct);
        PlayInfo? info = await GetPlayInfoCoreAsync(descriptor, item, _active.Token).ConfigureAwait(false);
        if (info == null)
        {
            return new PlayLaunchResult { Message = "获取播放地址失败。" };
        }

        if (info.Kind == PlayMediaKind.Audio)
        {
            try
            {
                string id = await _online.PlayUrlAsync(info.MediaUrl, _active.Token).ConfigureAwait(false);
                return new PlayLaunchResult { TrackId = id };
            }
            catch (Exception) when (!_active.IsCancellationRequested)
            {
                info = await GetPlayInfoCoreAsync(descriptor, item, _active.Token).ConfigureAwait(false);
                if (info == null)
                {
                    return new PlayLaunchResult { Message = "播放地址已过期，请重试。" };
                }

                string id = await _online.PlayUrlAsync(info.MediaUrl, _active.Token).ConfigureAwait(false);
                return new PlayLaunchResult { TrackId = id };
            }
        }

        return await LaunchVideoAsAudioAsync(info, descriptor, _active.Token).ConfigureAwait(false);
    }

    public async Task<string> DownloadResultAsync(
        SearchResultItem item,
        string targetDirectory,
        CancellationToken ct)
    {
        if (item == null || !item.IsPlayable)
        {
            throw new InvalidOperationException("该结果不可下载。");
        }

        PluginDescriptor? descriptor = _plugins.EnabledSearchPlugins()
            .FirstOrDefault(p => string.Equals(p.Id, item.PluginId, StringComparison.OrdinalIgnoreCase));
        PlayInfo? info = descriptor == null
            ? null
            : await GetPlayInfoCoreAsync(descriptor, item, ct).ConfigureAwait(false);
        if (info == null || string.IsNullOrWhiteSpace(info.MediaUrl))
        {
            throw new InvalidOperationException("获取下载地址失败。");
        }

        return await _downloads.EnqueueFromPlayInfoAsync(
            info, targetDirectory, new DownloadOptions(), ct).ConfigureAwait(false);
    }

    public void Cancel()
    {
        _active?.Cancel();
        lock (_gate)
        {
            foreach (string path in _activeAudioPaths.Values)
            {
                TryDelete(path);
            }

            _activeAudioPaths.Clear();
        }
    }

    public void ClearCache()
    {
        _cache.Clear();
        Raise(OnlineSearchStates.CacheCleared, "", "", "");
    }

    private async Task<PlayLaunchResult> LaunchVideoAsAudioAsync(
        PlayInfo info,
        PluginDescriptor descriptor,
        CancellationToken ct)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "YoMusicPlayer", "search-audio");
        Directory.CreateDirectory(tempRoot);
        string id = Guid.NewGuid().ToString("N");
        string videoPath = Path.Combine(tempRoot, id + ".part");
        string audioPath = Path.Combine(tempRoot, id + ".m4a");
        try
        {
            var policy = new NetworkPolicy
            {
                AllowedHosts = Intersect(descriptor.AllowedHosts, _config.Load().UserAllowedHosts),
                MaxBytes = _config.Load().OnlineAudio.MaxVideoBytes
            };
            await _gateway.DownloadToFileAsync(info.MediaUrl, videoPath, policy, null!, ct)
                .ConfigureAwait(false);
            await _ffmpeg.ExtractAudioAsync(videoPath, audioPath, null, ct).ConfigureAwait(false);
            TryDelete(videoPath);

            var track = new Track
            {
                Id = id,
                Path = audioPath,
                FileName = Path.GetFileName(audioPath),
                Title = info.Title,
                Artist = info.Artist,
                Format = "M4A",
                Status = TrackStatus.Ready,
                Origin = "SearchVideoAudio",
                IsEphemeral = true,
                SourceUrl = info.MediaUrl
            };
            _sink.AddEphemeral(track);
            _queue.Enqueue(new[] { id }, QueueInsertPosition.End);
            await _playback.PlayAsync(id, TimeSpan.Zero).ConfigureAwait(false);
            lock (_gate)
            {
                _activeAudioPaths[id] = audioPath;
            }

            return new PlayLaunchResult { TrackId = id, FromVideo = true };
        }
        catch (Exception)
        {
            TryDelete(videoPath);
            TryDelete(audioPath);
            return new PlayLaunchResult { Message = "视频转音频播放失败。" };
        }
    }

    private async Task<PlayInfo?> GetPlayInfoCoreAsync(
        PluginDescriptor descriptor,
        SearchResultItem item,
        CancellationToken ct)
    {
        var request = new PluginRpcRequest
        {
            Method = "playinfo_request",
            ItemId = item.Id
        };
        PluginRpcResponse requestResponse = await _plugins.InvokeAsync(descriptor.Id, request, ct)
            .ConfigureAwait(false);
        if (!requestResponse.Ok || requestResponse.FetchRequest == null)
        {
            return null;
        }

        FetchResult fetched = await FetchWithPolicyAsync(
            requestResponse.FetchRequest, descriptor.AllowedHosts, ct).ConfigureAwait(false);
        var parse = new PluginRpcRequest
        {
            Method = "playinfo_parse",
            ItemId = item.Id,
            FetchResult = fetched
        };
        PluginRpcResponse parseResponse = await _plugins.InvokeAsync(descriptor.Id, parse, ct)
            .ConfigureAwait(false);
        return parseResponse.Ok ? parseResponse.PlayInfo : null;
    }

    private async Task<FetchResult> FetchWithPolicyAsync(
        FetchRequest request,
        string[] pluginHosts,
        CancellationToken ct)
    {
        string[] intersection = Intersect(pluginHosts, _config.Load().UserAllowedHosts);
        if (intersection.Length == 0)
        {
            throw new NetworkGatewayException("HOST_NOT_ALLOWED", "目标主机不在允许列表中。");
        }

        return await _gateway.FetchAsync(request, intersection, ct).ConfigureAwait(false);
    }

    private (PluginDescriptor, SearchResultItem)? LocateItem(string itemId)
    {
        // Search result pages are not persisted; the id carries the plugin id as a prefix.
        string[] parts = (itemId ?? "").Split('|', 2);
        if (parts.Length == 2)
        {
            PluginDescriptor? descriptor = _plugins.EnabledSearchPlugins()
                .FirstOrDefault(p => string.Equals(p.Id, parts[0], StringComparison.OrdinalIgnoreCase));
            if (descriptor != null)
            {
                return (descriptor, new SearchResultItem
                {
                    Id = parts[1],
                    PluginId = descriptor.Id,
                    Site = descriptor.Name
                });
            }
        }

        return null;
    }

    private static string[] Intersect(string[]? left, IEnumerable<string>? right)
    {
        var set = new HashSet<string>(
            (right ?? Enumerable.Empty<string>()).Select(h => h.Trim()),
            StringComparer.OrdinalIgnoreCase);
        return (left ?? Array.Empty<string>())
            .Where(h => set.Contains(h.Trim()))
            .Select(h => h.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string BuildCacheKey(string keyword, int page, IEnumerable<string> pluginIds)
    {
        string ids = string.Join(",", pluginIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim().ToLowerInvariant())
            .OrderBy(id => id, StringComparer.Ordinal));
        return keyword + "|" + page.ToString() + "|" + ids;
    }

    private static bool IsAllowed(SearchResultItem item, bool filterPaywall)
    {
        if (!item.IsPlayable || item.RequiresLogin || item.IsTrial)
        {
            return false;
        }

        return !filterPaywall || !item.IsPaywalled;
    }

    private static OnlineSearchPage EmptyPage(string keyword, int page, int pageSize)
    {
        return new OnlineSearchPage
        {
            Keyword = keyword,
            Page = page,
            PageSize = pageSize,
            CachedAt = DateTimeOffset.Now
        };
    }

    private void RememberKeyword(string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return;
        }

        lock (_gate)
        {
            _searchHistory.RemoveAll(k => string.Equals(k, keyword, StringComparison.OrdinalIgnoreCase));
            _searchHistory.Insert(0, keyword.Trim());
            while (_searchHistory.Count > 50)
            {
                _searchHistory.RemoveAt(_searchHistory.Count - 1);
            }
        }

        AppConfig config = _config.Load();
        config.SearchHistory = _searchHistory.Take(50).ToList();
        _config.Save(config);
    }

    private void OnPluginStateChanged(object? sender, PluginStateChangedEventArgs e)
    {
        _cache.Clear();
        Raise(OnlineSearchStates.PluginChanged, "", e.PluginId, "");
    }

    private void Raise(string kind, string keyword, string pluginId, string message)
    {
        StateChanged?.Invoke(this, new OnlineSearchStateChangedEventArgs
        {
            Kind = kind,
            Keyword = keyword,
            PluginId = pluginId,
            Message = message
        });
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // Best effort.
        }
    }
}

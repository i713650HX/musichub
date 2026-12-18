#pragma warning disable CS0067
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core.Tests;

internal sealed class FakePlugins : IPluginManager
{
    public List<PluginDescriptor> Descriptors { get; } = new List<PluginDescriptor>();
    public List<SearchResultItem> Items { get; } = new List<SearchResultItem>();
    public List<PlayInfo> PlayInfos { get; } = new List<PlayInfo>();
    public int MaxConcurrent;
    public int SearchParseCalls;
    private int _current;
    private int _playInfoCalls;

    public event EventHandler<PluginStateChangedEventArgs>? StateChanged;

    public IReadOnlyList<PluginDescriptor> Plugins => Descriptors;
    public Task<PluginInstallResult> InstallAsync(string dllPath, CancellationToken ct) =>
        Task.FromResult(new PluginInstallResult());
    public bool Uninstall(string pluginId) => true;
    public Task EnableAsync(string pluginId, CancellationToken ct) => Task.CompletedTask;
    public void Disable(string pluginId, string reason) { }
    public Task<ResolvedStreamInfo?> ResolveAsync(string url, CancellationToken ct) => Task.FromResult<ResolvedStreamInfo?>(null);
    public IReadOnlyList<PluginDescriptor> EnabledSearchPlugins() => Descriptors;

    public Task<PluginRpcResponse> InvokeAsync(string pluginId, PluginRpcRequest request, CancellationToken ct)
    {
        int now = Interlocked.Increment(ref _current);
        MaxConcurrent = Math.Max(MaxConcurrent, now);
        try
        {
            var response = new PluginRpcResponse { Ok = true };
            switch (request.Method)
            {
                case "search_request":
                    response.FetchRequest = new FetchRequest { Url = "https://nas/search" };
                    break;
                case "search_parse":
                    Interlocked.Increment(ref SearchParseCalls);
                    response.Page = new SearchResultPage { Items = Items.ToList() };
                    break;
                case "playinfo_request":
                    response.FetchRequest = new FetchRequest { Url = "https://nas/play" };
                    break;
                case "playinfo_parse":
                    int index = Math.Min(_playInfoCalls++, PlayInfos.Count - 1);
                    response.PlayInfo = index >= 0 ? PlayInfos[index] : null;
                    break;
            }

            return Task.FromResult(response);
        }
        finally
        {
            Interlocked.Decrement(ref _current);
        }
    }
}

internal sealed class FakeGateway : INetworkGateway
{
    public Task<HttpResourceInfo> ProbeAsync(string url, NetworkPolicy policy, CancellationToken ct) =>
        Task.FromResult(new HttpResourceInfo());
    public Task DownloadToFileAsync(string url, string tempPath, NetworkPolicy policy, IProgress<DownloadProgress> progress, CancellationToken ct) =>
        Task.CompletedTask;
    public Task<FetchResult> FetchAsync(FetchRequest request, string[] pluginAllowedHosts, CancellationToken ct) =>
        Task.FromResult(new FetchResult { StatusCode = 200, Text = "{}" });
}

internal sealed class FakeOnline : IOnlinePlaybackService
{
    private int _attempt;
    public event EventHandler<OnlineBufferProgressEventArgs>? BufferProgress;
    public Task<string> PlayUrlAsync(string url, CancellationToken ct)
    {
        if (_attempt++ == 0 && url.Contains("expired", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("expired");
        }

        return Task.FromResult("new-track");
    }

    public void CancelPending() { }
}

internal sealed class FakeSink : IEphemeralTrackSink
{
    public void AddEphemeral(Track track) { }
    public void RemoveEphemeral(string trackId) { }
}

internal sealed class FakeQueue : IQueueService
{
    public event EventHandler? QueueChanged;
    public IReadOnlyList<string> TrackIds => Array.Empty<string>();
    public void Enqueue(IEnumerable<string> ids, QueueInsertPosition pos) { }
    public bool RemoveAt(int index) => false;
    public void Move(int fromIndex, int toIndex) { }
    public void Clear() { }
}

internal sealed class FakePlayback : IPlaybackEngine
{
    public event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;
    public event EventHandler<PlaybackErrorEventArgs>? Error;
    public Task PlayAsync(string trackId, TimeSpan startAt) => Task.CompletedTask;
    public void Restore(string trackId, TimeSpan position) { }
    public void Pause() { }
    public void Resume() { }
    public void Seek(TimeSpan position) { }
    public void SetVolume(float volume01) { }
    public void SetMuted(bool muted) { }
    public void SetMode(PlayMode mode) { }
    public void Next() { }
    public void Previous() { }
    public PlaybackSnapshot Snapshot => new PlaybackSnapshot();
    public void Dispose() { }
}

internal sealed class FakeFfmpeg : IFFmpegRuntime
{
    public bool IsAvailable => false;
    public string? Version => null;
    public bool EnsureExtractedAndVerified(out string? message) { message = "not available"; return false; }
    public string BuildArgument(TranscodeJob job, string inputPath, string outputPath) => "";
    public string BuildExtractAudioArgument(string inputPath, string outputPath, bool directCopy) => "";
    public Task ExtractAudioAsync(string videoPath, string outputPath, IProgress<DownloadProgress>? progress, CancellationToken ct) =>
        Task.CompletedTask;
}

internal sealed class FakeDownloads : IDownloadService
{
    public event EventHandler<DownloadJobChangedEventArgs>? JobChanged;
    public IReadOnlyList<DownloadJob> Jobs => Array.Empty<DownloadJob>();
    public Task<string> EnqueueAsync(string url, string targetDirectory, DownloadOptions options, CancellationToken ct) => Task.FromResult("job");
    public Task<string> EnqueueFromPlayInfoAsync(PlayInfo info, string targetDirectory, DownloadOptions options, CancellationToken ct) => Task.FromResult("job");
    public void Pause(string jobId) { }
    public void Resume(string jobId) { }
    public void Cancel(string jobId) { }
    public void Retry(string jobId) { }
}

public sealed class V3SearchTests
{
    private static OnlineSearchService Create(
        FakePlugins plugins,
        TempFolder folder,
        out ConfigStore config,
        FakeOnline? online = null,
        FakePlayback? playback = null)
    {
        string path = Path.Combine(folder.Root, "config.json");
        config = new ConfigStore(path);
        var storeConfig = new AppConfig();
        storeConfig.ComplianceAcknowledged.Online = true;
        storeConfig.ComplianceAcknowledged.Download = true;
        storeConfig.UserAllowedHosts.Add("nas");
        config.Save(storeConfig);

        return new OnlineSearchService(
            plugins, new FakeGateway(), config, online ?? new FakeOnline(),
            new FakeSink(), new FakeQueue(), playback ?? new FakePlayback(),
            new FakeFfmpeg(), new FakeDownloads());
    }

    private static PluginDescriptor Descriptor()
    {
        return new PluginDescriptor
        {
            Id = "p1",
            Name = "Test",
            State = PluginState.Enabled,
            Capabilities = new[] { "Search" },
            AllowedHosts = new[] { "nas" }
        };
    }

    [Fact]
    public async Task Search_PageIsCappedAtTenAndThirtyItems()
    {
        var plugins = new FakePlugins();
        plugins.Descriptors.Add(Descriptor());
        for (int i = 0; i < 40; i++)
        {
            plugins.Items.Add(new SearchResultItem { Id = i.ToString(), Site = "S", IsPlayable = true });
        }

        using var folder = new TempFolder();
        OnlineSearchService service = Create(plugins, folder, out ConfigStore config);

        OnlineSearchPage page = await service.SearchAsync("test", 99, CancellationToken.None);

        Assert.Equal(10, page.Page);
        Assert.Equal(30, page.Items.Count);
    }

    [Fact]
    public async Task Search_DeduplicatesBySiteAndId_AndCountsPaywalled()
    {
        var plugins = new FakePlugins();
        plugins.Descriptors.Add(Descriptor());
        plugins.Items.Add(new SearchResultItem { Id = "1", Site = "S", Title = "A", IsPlayable = true });
        plugins.Items.Add(new SearchResultItem { Id = "1", Site = "S", Title = "A2", IsPlayable = true });
        plugins.Items.Add(new SearchResultItem { Id = "2", Site = "S", Title = "VIP", IsPlayable = true, IsPaywalled = true });
        plugins.Items.Add(new SearchResultItem { Id = "3", Site = "S", Title = "Trial", IsPlayable = true, IsTrial = true });

        using var folder = new TempFolder();
        OnlineSearchService service = Create(plugins, folder, out ConfigStore config);

        OnlineSearchPage page = await service.SearchAsync("song", 1, CancellationToken.None);

        Assert.Single(page.Items);
        Assert.Equal(2, page.FilteredPaywallCount);
    }

    [Fact]
    public async Task Search_UsesCacheForRepeatedKey()
    {
        var plugins = new FakePlugins();
        plugins.Descriptors.Add(Descriptor());
        plugins.Items.Add(new SearchResultItem { Id = "1", Site = "S", IsPlayable = true });
        using var folder = new TempFolder();
        OnlineSearchService service = Create(plugins, folder, out ConfigStore config);

        await service.SearchAsync("cached", 1, CancellationToken.None);
        await service.SearchAsync("cached", 1, CancellationToken.None);

        Assert.Equal(1, plugins.SearchParseCalls);
        Assert.True(plugins.MaxConcurrent <= 3);
    }

    [Fact]
    public async Task Search_ConcurrencyNeverExceedsThree()
    {
        var plugins = new FakePlugins();
        for (int i = 0; i < 6; i++)
        {
            plugins.Descriptors.Add(new PluginDescriptor
            {
                Id = "p" + i,
                State = PluginState.Enabled,
                Capabilities = new[] { "Search" },
                AllowedHosts = new[] { "nas" }
            });
        }

        using var folder = new TempFolder();
        OnlineSearchService service = Create(plugins, folder, out ConfigStore config);
        await service.SearchAsync("many", 1, CancellationToken.None);
        Assert.True(plugins.MaxConcurrent <= 3);
    }

    [Fact]
    public async Task PlayResult_RefetchesOnceWhenStreamUrlExpired()
    {
        var plugins = new FakePlugins();
        plugins.Descriptors.Add(Descriptor());
        plugins.PlayInfos.Add(new PlayInfo
        {
            Kind = PlayMediaKind.Audio,
            MediaUrl = "https://nas/expired",
            Id = "1"
        });
        plugins.PlayInfos.Add(new PlayInfo
        {
            Kind = PlayMediaKind.Audio,
            MediaUrl = "https://nas/fresh",
            Id = "1"
        });
        var online = new FakeOnline();
        using var folder = new TempFolder();
        OnlineSearchService service = Create(plugins, folder, out ConfigStore config, online);

        PlayLaunchResult result = await service.PlayResultAsync(
            new SearchResultItem { Id = "1", PluginId = "p1", IsPlayable = true },
            CancellationToken.None);

        Assert.Equal("new-track", result.TrackId);
    }

    [Fact]
    public void ClearCache_RaisesEvent()
    {
        var plugins = new FakePlugins();
        using var folder = new TempFolder();
        OnlineSearchService service = Create(plugins, folder, out ConfigStore config);
        string? kind = null;
        service.StateChanged += (_, e) => kind = e.Kind;

        service.ClearCache();

        Assert.Equal(OnlineSearchStates.CacheCleared, kind);
    }
}

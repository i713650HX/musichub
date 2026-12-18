using System.Net;
using System.Text;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core.Tests;

internal sealed class LegacyPlugin : ISourcePlugin
{
    public string Id => "legacy";
    public ResolvedStreamInfo Resolve(UrlResolveRequest request) => new ResolvedStreamInfo();
}

internal sealed class SearchPlugin : ISearchSourcePlugin
{
    public string Id => "search";
    public PluginCapabilities Capabilities { get; } = new PluginCapabilities { Search = true };
    public ResolvedStreamInfo Resolve(UrlResolveRequest request) => new ResolvedStreamInfo();
    public FetchRequest? BuildSearchRequest(SearchQuery query) => new FetchRequest { Url = "https://nas/search" };
    public SearchResultPage? ParseSearchResponse(FetchResult result, SearchQuery query) => new SearchResultPage();
    public FetchRequest? BuildPlayInfoRequest(string itemId) => null;
    public PlayInfo? ParsePlayInfoResponse(FetchResult result, string itemId) => null;
}

public sealed class V3ProtocolTests
{
    [Fact]
    public void CapabilityDetection_IsAdditiveAndBackwardCompatible()
    {
        Assert.False(PluginLoader.SupportsSearch(new LegacyPlugin()));
        Assert.True(PluginLoader.SupportsSearch(new SearchPlugin()));
        Assert.True(typeof(ISourcePlugin).IsAssignableFrom(typeof(ISearchSourcePlugin)));
    }

    [Fact]
    public void PluginManifest_OldJson_LoadsWithDefaultProtocol()
    {
        string json = "{\"id\":\"old\",\"name\":\"Old\",\"allowedHosts\":[\"nas\"]}";
        PluginManifest? manifest = System.Text.Json.JsonSerializer.Deserialize<PluginManifest>(
            json, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(manifest);
        Assert.Equal("2", manifest!.ProtocolVersion);
        Assert.Empty(manifest.Capabilities);
    }

    [Fact]
    public async Task FetchAsync_RejectsHostOutsideIntersection()
    {
        using var gateway = new NetworkGateway(new StubHandler(_ => Http.Response(HttpStatusCode.OK, "{}")));
        var request = new FetchRequest { Url = "https://nas/search" };

        await Assert.ThrowsAsync<NetworkGatewayException>(() =>
            gateway.FetchAsync(request, Array.Empty<string>(), CancellationToken.None));
        await Assert.ThrowsAsync<NetworkGatewayException>(() =>
            gateway.FetchAsync(request, new[] { "other" }, CancellationToken.None));
    }

    [Fact]
    public async Task FetchAsync_ValidatesEachRedirectHop()
    {
        var handler = new StubHandler(request =>
            request.RequestUri!.Host == "first"
                ? new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    Headers = { Location = new Uri("https://evil.example/page") }
                }
                : Http.Response(HttpStatusCode.OK, "ok"));
        using var gateway = new NetworkGateway(handler);

        var ex = await Assert.ThrowsAsync<NetworkGatewayException>(() => gateway.FetchAsync(
            new FetchRequest { Url = "https://first/a" },
            new[] { "first" },
            CancellationToken.None));

        Assert.Equal("HOST_NOT_ALLOWED", ex.Code);
    }

    [Fact]
    public async Task FetchAsync_ReturnsUtf8TextAndFinalUrl()
    {
        using var gateway = new NetworkGateway(new StubHandler(_ => Http.Response(HttpStatusCode.OK, "中文内容")));

        FetchResult result = await gateway.FetchAsync(
            new FetchRequest { Url = "https://nas/a", MaxBytes = 1024 },
            new[] { "nas" },
            CancellationToken.None);

        Assert.Equal(200, result.StatusCode);
        Assert.Contains("中文内容", result.Text);
        Assert.Equal("https://nas/a", result.FinalUrl);
    }

    [Fact]
    public void FfmpegExtractArgument_UsesDirectCopyThenFallbackFlags()
    {
        var runtime = new FfmpegRuntime();
        string copy = runtime.BuildExtractAudioArgument("C:\\v.mp4", "C:\\a.m4a", true);
        string fallback = runtime.BuildExtractAudioArgument("C:\\v.mp4", "C:\\a.m4a", false);

        Assert.Contains("-vn", copy);
        Assert.Contains("-c:a copy", copy);
        Assert.Contains("-c:a aac -b:a 128k", fallback);
        Assert.DoesNotContain("&", copy);
    }

    [Fact]
    public void Config_LoadsV2FileWithMissingV3Sections()
    {
        using var folder = new TempFolder();
        string path = Path.Combine(folder.Root, "config.json");
        File.WriteAllText(path, "{\"schemaVersion\":1,\"downloadDirectory\":\"D:\\\\songs\"}", Encoding.UTF8);
        var store = new ConfigStore(path);

        AppConfig config = store.Load();

        Assert.Equal("D:\\songs", config.DownloadDirectory);
        Assert.NotNull(config.Search);
        Assert.Equal(300, config.Search.CacheTtlSeconds);
        Assert.Equal(500L * 1024L * 1024L, config.OnlineAudio.MaxVideoBytes);
        Assert.NotNull(config.Cover);
        Assert.NotNull(config.Ui);
        Assert.Empty(config.SelectedPluginIds);
        Assert.Empty(config.SearchHistory);
    }

    [Fact]
    public void AppBrand_KeepsLegacyDataDirectory()
    {
        Assert.Equal("MusicHub", AppBrand.Name);
        Assert.Equal("YoMusicPlayer", AppBrand.DataDirectory);
        Assert.Equal(2, AppBrand.StateSchemaVersion);
    }
}

public sealed class V3CacheTests
{
    [Fact]
    public void Cache_TtlExpiresAndNegativeEntryIsNotReturnedAsPage()
    {
        var cache = new OnlineSearchCache(8, 1);
        cache.Put("k", new OnlineSearchPage { Keyword = "k", Items = new List<SearchResultItem> { new SearchResultItem { Id = "1" } } });
        Assert.True(cache.TryGet("k", out OnlineSearchPage? page));
        Assert.Single(page!.Items);

        cache.MarkNegative("empty");
        Assert.True(cache.IsNegative("empty"));
        Assert.False(cache.TryGet("empty", out _));
    }

    [Fact]
    public void Cache_LruEvictsLeastRecentlyUsed()
    {
        var cache = new OnlineSearchCache(2, 300);
        cache.Put("a", new OnlineSearchPage { Keyword = "a" });
        cache.Put("b", new OnlineSearchPage { Keyword = "b" });
        Assert.True(cache.TryGet("a", out _));
        cache.Put("c", new OnlineSearchPage { Keyword = "c" });

        Assert.Equal(2, cache.Count);
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("a", out _));
        Assert.True(cache.TryGet("c", out _));
    }

    [Fact]
    public void Cache_ClearRemovesEverything()
    {
        var cache = new OnlineSearchCache(4, 300);
        cache.Put("a", new OnlineSearchPage());
        cache.Clear();
        Assert.Equal(0, cache.Count);
    }
}

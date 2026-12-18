namespace MusicPlayer.PluginAbstractions;

/// <summary>
/// The only entry point a source plugin exposes. A plugin never references Core.
/// </summary>
public interface ISourcePlugin
{
    string Id { get; }

    ResolvedStreamInfo Resolve(UrlResolveRequest request);
}

public sealed class UrlResolveRequest
{
    public string Url { get; set; } = "";
    public string SourceType { get; set; } = "";
    public string[] AllowedHosts { get; set; } = Array.Empty<string>();
}

public sealed class ResolvedStreamInfo
{
    public string StreamUrl { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string FormatHint { get; set; } = "";
    public double DurationSeconds { get; set; }
    public string PluginId { get; set; } = "";
}

// v3 additions. Existing members above are unchanged; old plug-ins keep compiling.
public sealed class PluginCapabilities
{
    public bool Search { get; set; }
    public bool Resolve { get; set; }
    public bool Fetch { get; set; }
    public bool PlayInfo { get; set; }
    public bool Cover { get; set; }
}

public sealed class SearchQuery
{
    public string Keyword { get; set; } = "";
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string Sort { get; set; } = "";
}

public sealed class FetchRequest
{
    public string Url { get; set; } = "";
    public string Method { get; set; } = "GET";
    public Dictionary<string, string> Headers { get; set; } = new Dictionary<string, string>();
    public string Body { get; set; } = "";
    public long MaxBytes { get; set; } = 2L * 1024L * 1024L;
    public int TimeoutSeconds { get; set; } = 10;

    // Optional host-managed session. Empty means a plain request (all legacy plugins).
    // "BiliWbi" asks the host to obtain an anonymous device id + WBI signature and apply
    // them to this request before sending. Plug-ins never handle cookies or crypto.
    public string SessionKind { get; set; } = "";
}

public sealed class FetchResult
{
    public int StatusCode { get; set; }
    public string ContentType { get; set; } = "";
    public string Text { get; set; } = "";
    public byte[] Bytes { get; set; } = Array.Empty<byte>();
    public string FinalUrl { get; set; } = "";
}

public sealed class SearchResultItem
{
    public string Id { get; set; } = "";
    public string PluginId { get; set; } = "";
    public string Site { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string DurationText { get; set; } = "";
    public string CoverUrl { get; set; } = "";
    public bool IsPlayable { get; set; }
    public bool IsPaywalled { get; set; }
    public bool RequiresLogin { get; set; }
    public bool IsTrial { get; set; }
    public string Reason { get; set; } = "";
}

public sealed class SearchResultPage
{
    public List<SearchResultItem> Items { get; set; } = new List<SearchResultItem>();
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public int TotalCount { get; set; }
    public bool HasMore { get; set; }
}

public enum PlayMediaKind
{
    Audio,
    Video
}

public sealed class PlayInfo
{
    public string Id { get; set; } = "";
    public string PluginId { get; set; } = "";
    public string MediaUrl { get; set; } = "";
    public PlayMediaKind Kind { get; set; } = PlayMediaKind.Audio;
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public double DurationSeconds { get; set; }
    public string FormatHint { get; set; } = "";
    public DateTimeOffset? ExpiresAt { get; set; }
}

/// <summary>
/// Optional v3 capability. Plug-ins only describe requests; the host performs all network I/O.
/// </summary>
public interface ISearchSourcePlugin : ISourcePlugin
{
    PluginCapabilities Capabilities { get; }

    FetchRequest? BuildSearchRequest(SearchQuery query);

    SearchResultPage? ParseSearchResponse(FetchResult result, SearchQuery query);

    FetchRequest? BuildPlayInfoRequest(string itemId);

    PlayInfo? ParsePlayInfoResponse(FetchResult result, string itemId);
}

public sealed class PluginManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string SourceType { get; set; } = "";
    public string AuthorizationStatement { get; set; } = "";
    public string[] AllowedHosts { get; set; } = Array.Empty<string>();
    public string Version { get; set; } = "";
    public string AbiVersion { get; set; } = "";
    public string[] Capabilities { get; set; } = Array.Empty<string>();
    public string ProtocolVersion { get; set; } = "2";
}

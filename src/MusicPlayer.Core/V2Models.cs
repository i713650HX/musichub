using System.Globalization;
using System.Text;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

// Extra enum from the v2 architecture, kept in addition to the string-typed fields
// fixed by team-lead.
public enum PluginSourceType
{
    UserOwned,
    PublicDomain,
    CreativeCommons,
    UserProvidedUrl
}

public enum DownloadStatus
{
    Queued,
    Running,
    Paused,
    Completed,
    Failed,
    Canceled
}

public enum TranscodeStatus
{
    Queued,
    Running,
    Completed,
    Failed,
    Canceled
}

public enum DownloadProgressKind
{
    Probe,
    Downloading,
    Retrying,
    Paused,
    Completed,
    Failed,
    Transcoding
}

public sealed class PluginDescriptor
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string SourceType { get; set; } = "";
    public string AuthorizationStatement { get; set; } = "";
    public string[] AllowedHosts { get; set; } = Array.Empty<string>();
    public string Version { get; set; } = "";
    public string DllPath { get; set; } = "";
    public string DllSha256 { get; set; } = "";
    public PluginState State { get; set; }
    public string DisabledReason { get; set; } = "";
    public string[] Capabilities { get; set; } = Array.Empty<string>();
    public string ProtocolVersion { get; set; } = "2";
}

public sealed class PluginInstallResult
{
    public bool Success { get; set; }
    public string PluginId { get; set; } = "";
    public string Message { get; set; } = "";
}

public sealed class PluginStateChangedEventArgs : EventArgs
{
    public string PluginId { get; set; } = "";
    public PluginState State { get; set; }
    public string Reason { get; set; } = "";
}

public sealed class PluginRpcRequest
{
    public int Id { get; set; }
    public string Method { get; set; } = "";
    public UrlResolveRequest? Params { get; set; }
    public PluginCapabilities? Capabilities { get; set; }
    public SearchQuery? Query { get; set; }
    public FetchRequest? FetchRequest { get; set; }
    public FetchResult? FetchResult { get; set; }
    public SearchResultPage? Page { get; set; }
    public PlayInfo? PlayInfo { get; set; }
    public string ItemId { get; set; } = "";
}

public sealed class PluginRpcResponse
{
    public int Id { get; set; }
    public bool Ok { get; set; }
    public ResolvedStreamInfo? Result { get; set; }
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
    public PluginCapabilities? Capabilities { get; set; }
    public FetchRequest? FetchRequest { get; set; }
    public SearchResultPage? Page { get; set; }
    public PlayInfo? PlayInfo { get; set; }
}

public static class ComplianceExtensions
{
    public static bool IsAllowed(this IComplianceService service, ComplianceFeature feature, out string message)
    {
        if (service != null && service.IsAcknowledged(feature))
        {
            message = string.Empty;
            return true;
        }

        message = feature switch
        {
            ComplianceFeature.Online => "在线播放需先在设置中确认合规声明。",
            ComplianceFeature.Download => "下载需先在设置中确认合规声明。",
            ComplianceFeature.Plugin => "插件功能需先在设置中确认合规声明。",
            _ => "该功能需先确认合规声明。"
        };
        return false;
    }
}

public sealed class NetworkPolicy
{
    public int ConnectTimeoutSeconds { get; set; } = 10;
    public int ReadIdleTimeoutSeconds { get; set; } = 30;
    public long MaxBytes { get; set; } = 200L * 1024L * 1024L;
    public long SpeedLimitBytesPerSec { get; set; }
    public string[] AllowedHosts { get; set; } = Array.Empty<string>();
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public long StartOffset { get; set; }
}

public sealed class HttpResourceInfo
{
    public string FinalUrl { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long ContentLength { get; set; } = -1;
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public int StatusCode { get; set; }
}

public sealed class DownloadProgress
{
    public long ReceivedBytes { get; set; }
    public long TotalBytes { get; set; }
    public double SpeedBytesPerSec { get; set; }
    public int RetryCount { get; set; }
    public DownloadProgressKind Kind { get; set; }
    public string? Message { get; set; }
}

public sealed class NetworkGatewayException : Exception
{
    public NetworkGatewayException(string code, string message, int? statusCode = null)
        : base(message)
    {
        Code = code;
        StatusCode = statusCode;
    }

    public string Code { get; }
    public int? StatusCode { get; }
}

public sealed class DownloadOptions
{
    public string PreferredFileName { get; set; } = "";
    public long SpeedLimitBytesPerSec { get; set; }
    public int MaxRetry { get; set; } = 3;
    public bool AutoImportToLibrary { get; set; } = true;
}

public sealed class DownloadJob
{
    public string Id { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string FileName { get; set; } = "";
    public string FinalPath { get; set; } = "";
    public string TempPath { get; set; } = "";
    public string Status { get; set; } = "";
    public long ReceivedBytes { get; set; }
    public long TotalBytes { get; set; }
    public double SpeedBytesPerSec { get; set; }
    public int RetryCount { get; set; }
    public string ErrorMessage { get; set; } = "";
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class DownloadJobChangedEventArgs : EventArgs
{
    public string JobId { get; set; } = "";
    public ChangeKind Kind { get; set; }
    public DownloadJob Snapshot { get; set; } = new DownloadJob();
}

public sealed class TranscodePreset
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string OutputFormat { get; set; } = "";
    public int? BitrateKbps { get; set; }
    public int? SampleRate { get; set; }
    public int? Channels { get; set; }
    public string NamingTemplate { get; set; } = "{title}";
}

public sealed class TranscodeOptions
{
    public string PresetId { get; set; } = "";
    public string OutputFormat { get; set; } = "";
    public string OutputDirectory { get; set; } = "";
    public string NamingTemplate { get; set; } = "{title}";
    public int? BitrateKbps { get; set; }
    public int? SampleRate { get; set; }
    public int? Channels { get; set; }
    public bool DeleteSourceOnSuccess { get; set; }
    public int Index { get; set; }
}

public sealed class TranscodeJob
{
    public string Id { get; set; } = "";
    public string SourcePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public string OutputPath { get; set; } = "";
    public string TempOutputPath { get; set; } = "";
    public string Status { get; set; } = "";
    public string PresetId { get; set; } = "";
    public string OutputFormat { get; set; } = "";
    public double Progress01 { get; set; }
    public TimeSpan ProcessedDuration { get; set; }
    public TimeSpan TotalDuration { get; set; }
    public string ErrorMessage { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class TranscodeJobChangedEventArgs : EventArgs
{
    public string JobId { get; set; } = "";
    public ChangeKind Kind { get; set; }
    public TranscodeJob Snapshot { get; set; } = new TranscodeJob();
}

public sealed class OnlineBufferProgressEventArgs : EventArgs
{
    public string Url { get; set; } = "";
    public DownloadProgress Progress { get; set; } = new DownloadProgress();
}

public sealed class AcknowledgementFlags
{
    public bool Online { get; set; }
    public bool Download { get; set; }
    public bool Plugin { get; set; }
}

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 1;
    public AcknowledgementFlags ComplianceAcknowledged { get; set; } = new AcknowledgementFlags();
    public string DownloadDirectory { get; set; } = "";
    public string TranscodeOutputDirectory { get; set; } = "";
    public int DownloadConcurrency { get; set; } = 2;
    public int TranscodeConcurrency { get; set; } = 1;
    public long SpeedLimitBytesPerSec { get; set; }
    public List<string> UserAllowedHosts { get; set; } = new List<string>();
    public List<TranscodePreset> CustomPresets { get; set; } = new List<TranscodePreset>();
    public bool FfmpegDisabled { get; set; }
    public string FfmpegVersion { get; set; } = "";

    // v3 additions. All optional with defaults; state.json schema stays 2.
    public SearchConfig Search { get; set; } = new SearchConfig();
    public OnlineAudioConfig OnlineAudio { get; set; } = new OnlineAudioConfig();
    public CoverConfig Cover { get; set; } = new CoverConfig();
    public UiConfig Ui { get; set; } = new UiConfig();
    public List<string> SelectedPluginIds { get; set; } = new List<string>();
    public List<string> SearchHistory { get; set; } = new List<string>();
}

public sealed class AppHistory
{
    public int SchemaVersion { get; set; } = 1;
    public List<DownloadJob> DownloadHistory { get; set; } = new List<DownloadJob>();
    public List<TranscodeJob> TranscodeHistory { get; set; } = new List<TranscodeJob>();
}

/// <summary>
/// Safe file-name renderer for the v2 naming template variables.
/// </summary>
public static class NamingTemplate
{
    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    public static string Render(
        string template,
        string? title,
        string? artist,
        string? album,
        int index,
        DateTimeOffset date)
    {
        string value = string.IsNullOrWhiteSpace(template) ? "{title}" : template;
        value = value
            .Replace("{title}", title ?? "unknown", StringComparison.OrdinalIgnoreCase)
            .Replace("{artist}", artist ?? "unknown", StringComparison.OrdinalIgnoreCase)
            .Replace("{album}", album ?? "unknown", StringComparison.OrdinalIgnoreCase)
            .Replace("{index}", index.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", date.ToString("yyyyMMdd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            builder.Append(Array.IndexOf(Invalid, c) >= 0 || c == '\r' || c == '\n' ? '_' : c);
        }

        string result = builder.ToString().Trim(' ', '.');
        return result.Length == 0 ? "track" : result;
    }
}

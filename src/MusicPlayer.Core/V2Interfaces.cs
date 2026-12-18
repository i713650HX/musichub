using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

// v3 additive declarations: v2 members above/below are unchanged.

public interface IPluginManager
{
    IReadOnlyList<PluginDescriptor> Plugins { get; }
    event EventHandler<PluginStateChangedEventArgs>? StateChanged;
    Task<PluginInstallResult> InstallAsync(string dllPath, CancellationToken ct);
    bool Uninstall(string pluginId);
    Task EnableAsync(string pluginId, CancellationToken ct);
    void Disable(string pluginId, string reason);
    Task<ResolvedStreamInfo?> ResolveAsync(string url, CancellationToken ct);

    // v3 additions.
    IReadOnlyList<PluginDescriptor> EnabledSearchPlugins();
    Task<PluginRpcResponse> InvokeAsync(string pluginId, PluginRpcRequest request, CancellationToken ct);

    // v3.1: ships-with-the-app plug-ins. Verified (IL scan + manifest) then enabled by default.
    // Default implementation keeps legacy/test implementations source-compatible.
    Task<PluginInstallResult> RegisterBuiltInAsync(string dllPath, CancellationToken ct)
        => Task.FromResult(new PluginInstallResult { Message = "内置插件注册不受支持。" });
}

public interface INetworkGateway
{
    Task<HttpResourceInfo> ProbeAsync(string url, NetworkPolicy policy, CancellationToken ct);
    Task DownloadToFileAsync(
        string url,
        string tempPath,
        NetworkPolicy policy,
        IProgress<DownloadProgress> progress,
        CancellationToken ct);

    // v3: declarative fetch executed by the host, never by plug-in code.
    Task<FetchResult> FetchAsync(FetchRequest request, string[] pluginAllowedHosts, CancellationToken ct);
}

public interface IDownloadService
{
    IReadOnlyList<DownloadJob> Jobs { get; }
    event EventHandler<DownloadJobChangedEventArgs>? JobChanged;
    Task<string> EnqueueAsync(string url, string targetDirectory, DownloadOptions options, CancellationToken ct);
    Task<string> EnqueueFromPlayInfoAsync(PlayInfo info, string targetDirectory, DownloadOptions options, CancellationToken ct);
    void Pause(string jobId);
    void Resume(string jobId);
    void Cancel(string jobId);
    void Retry(string jobId);
}

public interface ITranscodeService
{
    IReadOnlyList<TranscodeJob> Jobs { get; }
    IReadOnlyList<TranscodePreset> Presets { get; }
    event EventHandler<TranscodeJobChangedEventArgs>? JobChanged;
    Task<string> EnqueueAsync(string sourcePath, TranscodeOptions options, CancellationToken ct);
    void Cancel(string jobId);
}

public interface IOnlinePlaybackService
{
    event EventHandler<OnlineBufferProgressEventArgs>? BufferProgress;
    Task<string> PlayUrlAsync(string url, CancellationToken ct);
    void CancelPending();
}

public interface IComplianceService
{
    bool IsAcknowledged(ComplianceFeature feature);
    void Acknowledge(ComplianceFeature feature);
}

public interface IFFmpegRuntime
{
    bool IsAvailable { get; }
    string? Version { get; }
    bool EnsureExtractedAndVerified(out string? message);
    string BuildArgument(TranscodeJob job, string inputPath, string outputPath);
    string BuildExtractAudioArgument(string inputPath, string outputPath, bool directCopy);
    Task ExtractAudioAsync(string videoPath, string outputPath, IProgress<DownloadProgress>? progress, CancellationToken ct);
}

public interface IEphemeralTrackSink
{
    void AddEphemeral(Track track);
    void RemoveEphemeral(string trackId);
}

public interface IConfigStore
{
    AppConfig Load();
    void Save(AppConfig config);
    string ConfigFilePath { get; }
}

public interface IHistoryStore
{
    AppHistory Load();
    void Save(AppHistory history);
    string HistoryFilePath { get; }
}

public interface IPluginHostRuntime
{
    void Run(string[] args);
}

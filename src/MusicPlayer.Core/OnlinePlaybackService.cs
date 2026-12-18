namespace MusicPlayer.Core;

/// <summary>
/// Buffers a direct media link into a cache file, exposes it as an ephemeral track,
/// and hands it to the existing queue and playback engine. Playback is never modified.
/// </summary>
public sealed class OnlinePlaybackService : IOnlinePlaybackService
{
    private const long MaxOnlineBytes = 200L * 1024L * 1024L;
    private readonly object _gate = new object();
    private readonly INetworkGateway _gateway;
    private readonly IComplianceService _compliance;
    private readonly IEphemeralTrackSink _sink;
    private readonly IQueueService _queue;
    private readonly IPlaybackEngine _playback;
    private readonly IConfigStore _config;
    private CancellationTokenSource? _pending;
    private string? _pendingTrackId;
    private string? _pendingPath;

    public OnlinePlaybackService(
        INetworkGateway gateway,
        IComplianceService compliance,
        IEphemeralTrackSink sink,
        IQueueService queue,
        IPlaybackEngine playback,
        IConfigStore config)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _compliance = compliance ?? throw new ArgumentNullException(nameof(compliance));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _playback = playback ?? throw new ArgumentNullException(nameof(playback));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    public event EventHandler<OnlineBufferProgressEventArgs>? BufferProgress;

    public async Task<string> PlayUrlAsync(string url, CancellationToken ct)
    {
        if (!_compliance.IsAllowed(ComplianceFeature.Online, out string message))
        {
            throw new InvalidOperationException(message);
        }

        CancelPending();
        var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_gate)
        {
            _pending = linked;
        }

        string id = Guid.NewGuid().ToString("N");
        string cache = Path.Combine(Path.GetTempPath(), "YoMusicPlayer", "cache");
        Directory.CreateDirectory(cache);
        string tempPath = Path.Combine(cache, id + ".part");
        lock (_gate)
        {
            _pendingTrackId = id;
            _pendingPath = tempPath;
        }

        try
        {
            var policy = new NetworkPolicy
            {
                AllowedHosts = _config.Load().UserAllowedHosts.ToArray(),
                MaxBytes = MaxOnlineBytes
            };

            var progress = new Progress<DownloadProgress>(p =>
                BufferProgress?.Invoke(this, new OnlineBufferProgressEventArgs
                {
                    Url = url,
                    Progress = p
                }));

            await _gateway.DownloadToFileAsync(url, tempPath, policy, progress, linked.Token)
                .ConfigureAwait(false);

            AudioFormatKind kind = SniffTempFile(tempPath);
            if (kind == AudioFormatKind.Unsupported)
            {
                throw new InvalidOperationException("该链接的内容不是受支持的音频格式。");
            }

            string extension = ExtensionFor(kind);
            string finalPath = Path.Combine(cache, id + extension);
            File.Move(tempPath, finalPath, overwrite: false);

            var track = new Track
            {
                Id = id,
                Path = finalPath,
                FileName = Path.GetFileName(finalPath),
                Title = Path.GetFileNameWithoutExtension(url),
                Artist = "未知艺术家",
                Album = "未知专辑",
                Format = extension.TrimStart('.').ToUpperInvariant(),
                Status = TrackStatus.Ready,
                Origin = "UrlStream",
                IsEphemeral = true,
                SourceUrl = url
            };

            linked.Token.ThrowIfCancellationRequested();
            _sink.AddEphemeral(track);
            _queue.Enqueue(new[] { id }, QueueInsertPosition.End);
            await _playback.PlayAsync(id, TimeSpan.Zero).ConfigureAwait(false);
            return id;
        }
        catch (OperationCanceledException)
        {
            CleanupPending();
            throw;
        }
        catch (Exception ex)
        {
            CleanupPending();
            throw new InvalidOperationException(
                ex is NetworkGatewayException gatewayError ? gatewayError.Message : "在线播放失败，请检查链接。",
                ex);
        }
    }

    public void CancelPending()
    {
        CancellationTokenSource? source;
        lock (_gate)
        {
            source = _pending;
            _pending = null;
        }

        if (source != null)
        {
            try
            {
                source.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already completed.
            }
        }

        CleanupPending();
    }

    private void CleanupPending()
    {
        string? id;
        string? path;
        lock (_gate)
        {
            id = _pendingTrackId;
            path = _pendingPath;
            _pendingTrackId = null;
            _pendingPath = null;
        }

        if (!string.IsNullOrEmpty(id))
        {
            try
            {
                _sink.RemoveEphemeral(id);
            }
            catch (Exception)
            {
                // Best effort.
            }
        }

        try
        {
            if (!string.IsNullOrEmpty(path))
            {
                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !string.IsNullOrEmpty(id))
                {
                    foreach (string candidate in Directory.GetFiles(directory, id + ".*"))
                    {
                        File.Delete(candidate);
                    }
                }
            }
        }
        catch (Exception)
        {
            // Best effort cleanup.
        }
    }

    private static AudioFormatKind SniffTempFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[FormatSniffer.HeaderBytes];
            int read = stream.Read(buffer, 0, buffer.Length);
            return FormatSniffer.DetectFromBytes(buffer.AsSpan(0, read));
        }
        catch (Exception)
        {
            return AudioFormatKind.Unsupported;
        }
    }

    private static string ExtensionFor(AudioFormatKind kind)
    {
        return kind switch
        {
            AudioFormatKind.Mp3 => ".mp3",
            AudioFormatKind.Wav => ".wav",
            AudioFormatKind.Flac => ".flac",
            AudioFormatKind.OggVorbis => ".ogg",
            AudioFormatKind.M4A => ".m4a",
            AudioFormatKind.Mp4 => ".mp4",
            AudioFormatKind.Aac => ".aac",
            _ => ".bin"
        };
    }
}

using System.Net;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

/// <summary>
/// Direct-link download queue. Each job owns a .part file and is renamed only on success.
/// </summary>
public sealed class DownloadService : IDownloadService
{
    private const long MaxDownloadBytes = 200L * 1024L * 1024L;

    private readonly object _gate = new object();
    private readonly List<DownloadJob> _jobs = new List<DownloadJob>();
    private readonly Dictionary<string, CancellationTokenSource> _cancellations =
        new Dictionary<string, CancellationTokenSource>(StringComparer.OrdinalIgnoreCase);
    private readonly INetworkGateway _gateway;
    private readonly IComplianceService _compliance;
    private readonly IConfigStore _config;
    private readonly IHistoryStore _history;
    private readonly ILibraryService _library;
    private readonly IFFmpegRuntime? _ffmpeg;

    public DownloadService(
        INetworkGateway gateway,
        IComplianceService compliance,
        IConfigStore config,
        IHistoryStore history,
        ILibraryService library)
        : this(gateway, compliance, config, history, library, null)
    {
    }

    public DownloadService(
        INetworkGateway gateway,
        IComplianceService compliance,
        IConfigStore config,
        IHistoryStore history,
        ILibraryService library,
        IFFmpegRuntime? ffmpeg)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _compliance = compliance ?? throw new ArgumentNullException(nameof(compliance));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _ffmpeg = ffmpeg;
    }

    public event EventHandler<DownloadJobChangedEventArgs>? JobChanged;

    public IReadOnlyList<DownloadJob> Jobs
    {
        get
        {
            lock (_gate)
            {
                return _jobs.Select(Clone).ToList();
            }
        }
    }

    public Task<string> EnqueueAsync(
        string url,
        string targetDirectory,
        DownloadOptions options,
        CancellationToken ct)
    {
        if (!_compliance.IsAllowed(ComplianceFeature.Download, out string message))
        {
            throw new InvalidOperationException(message);
        }

        try
        {
            NetworkGateway.ValidateUrl(url, new NetworkPolicy
            {
                AllowedHosts = _config.Load().UserAllowedHosts.ToArray()
            });
        }
        catch (NetworkGatewayException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }

        DownloadOptions effective = options ?? new DownloadOptions();
        string directory = string.IsNullOrWhiteSpace(targetDirectory)
            ? _config.Load().DownloadDirectory
            : targetDirectory;
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads");
        }

        Directory.CreateDirectory(directory);
        string suggested = suggestedFileName(url, effective.PreferredFileName);
        string finalPath = ResolveConflict(Path.Combine(directory, suggested));
        var job = new DownloadJob
        {
            Id = Guid.NewGuid().ToString("N"),
            SourceUrl = url,
            FileName = Path.GetFileName(finalPath),
            FinalPath = finalPath,
            TempPath = finalPath + ".part",
            Status = "Queued",
            TotalBytes = -1,
            CreatedAt = DateTimeOffset.Now
        };

        lock (_gate)
        {
            _jobs.Add(job);
        }

        Raise(job, ChangeKind.Added);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_gate)
        {
            _cancellations[job.Id] = cts;
        }

        _ = Task.Run(() => RunAsync(job, effective, cts.Token));
        return Task.FromResult(job.Id);
    }

    public Task<string> EnqueueFromPlayInfoAsync(
        PlayInfo info,
        string targetDirectory,
        DownloadOptions options,
        CancellationToken ct)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.MediaUrl))
        {
            throw new InvalidOperationException("下载地址无效。");
        }

        if (!_compliance.IsAllowed(ComplianceFeature.Download, out string gateMessage))
        {
            throw new InvalidOperationException(gateMessage);
        }

        DownloadOptions effective = options ?? new DownloadOptions();
        string directory = string.IsNullOrWhiteSpace(targetDirectory)
            ? _config.Load().DownloadDirectory
            : targetDirectory;
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads");
        }

        Directory.CreateDirectory(directory);
        string suggested = suggestedFileName(info.MediaUrl, info.Title + ".mp3");
        string finalPath = ResolveConflict(Path.Combine(directory, suggested));
        var job = new DownloadJob
        {
            Id = Guid.NewGuid().ToString("N"),
            SourceUrl = info.MediaUrl,
            FileName = Path.GetFileName(finalPath),
            FinalPath = finalPath,
            TempPath = finalPath + ".part",
            Status = "Queued",
            TotalBytes = -1,
            CreatedAt = DateTimeOffset.Now
        };

        lock (_gate)
        {
            _jobs.Add(job);
        }

        Raise(job, ChangeKind.Added);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_gate)
        {
            _cancellations[job.Id] = cts;
        }

        _ = Task.Run(() => RunFromPlayInfoAsync(job, info, effective, cts.Token));
        return Task.FromResult(job.Id);
    }

    private async Task RunFromPlayInfoAsync(DownloadJob job, PlayInfo info, DownloadOptions options, CancellationToken ct)
    {
        string? videoPath = null;
        try
        {
            job.Status = "Running";
            Raise(job, ChangeKind.Updated);
            var policy = new NetworkPolicy
            {
                AllowedHosts = _config.Load().UserAllowedHosts.ToArray(),
                MaxBytes = info.Kind == PlayMediaKind.Video
                    ? 500L * 1024L * 1024L
                    : 200L * 1024L * 1024L,
                SpeedLimitBytesPerSec = options.SpeedLimitBytesPerSec
            };

            var progress = new Progress<DownloadProgress>(p =>
            {
                job.ReceivedBytes = p.ReceivedBytes;
                job.SpeedBytesPerSec = p.SpeedBytesPerSec;
                job.Status = p.Kind == DownloadProgressKind.Transcoding ? "Running" : job.Status;
                Raise(job, ChangeKind.Updated);
            });

            string audioTemp = job.TempPath;
            if (info.Kind == PlayMediaKind.Video)
            {
                videoPath = Path.Combine(Path.GetTempPath(), "YoMusicPlayer", "video", job.Id + ".part");
                Directory.CreateDirectory(Path.GetDirectoryName(videoPath)!);
                await _gateway.DownloadToFileAsync(info.MediaUrl, videoPath, policy, progress, ct)
                    .ConfigureAwait(false);
                if (_ffmpeg == null)
                {
                    throw new InvalidOperationException("转码组件不可用，无法下载该视频。");
                }

                ((IProgress<DownloadProgress>)progress).Report(new DownloadProgress
                {
                    Kind = DownloadProgressKind.Transcoding,
                    Message = "正在提取音频。"
                });
                await _ffmpeg.ExtractAudioAsync(videoPath, audioTemp, progress, ct).ConfigureAwait(false);
                TryDelete(videoPath);
                videoPath = null;
            }
            else
            {
                await _gateway.DownloadToFileAsync(info.MediaUrl, audioTemp, policy, progress, ct)
                    .ConfigureAwait(false);
            }

            string final = ResolveConflict(job.FinalPath);
            File.Move(audioTemp, final, overwrite: false);
            job.FinalPath = final;
            job.FileName = Path.GetFileName(final);
            job.ReceivedBytes = new FileInfo(final).Length;
            job.TotalBytes = job.ReceivedBytes;
            job.Status = "Completed";
            job.CompletedAt = DateTimeOffset.Now;
            Raise(job, ChangeKind.Updated);
        }
        catch (OperationCanceledException)
        {
            job.Status = "Canceled";
            Raise(job, ChangeKind.Updated);
        }
        catch (Exception ex)
        {
            job.ErrorMessage = Friendly(ex);
            job.Status = "Failed";
            Raise(job, ChangeKind.Updated);
        }
        finally
        {
            TryDelete(videoPath);
            TryDelete(job.TempPath);
            lock (_gate)
            {
                if (_cancellations.TryGetValue(job.Id, out CancellationTokenSource? cts))
                {
                    cts.Dispose();
                    _cancellations.Remove(job.Id);
                }
            }
        }
    }

    private static void TryDelete(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // Best effort.
        }
    }

    public void Pause(string jobId)
    {
        Update(jobId, job =>
        {
            if (job.Status == "Running" || job.Status == "Queued")
            {
                CancelToken(jobId);
                job.Status = "Paused";
            }
        });
    }

    public void Resume(string jobId)
    {
        DownloadJob? job;
        lock (_gate)
        {
            job = _jobs.FirstOrDefault(j => string.Equals(j.Id, jobId, StringComparison.OrdinalIgnoreCase));
            if (job == null || job.Status != "Paused")
            {
                return;
            }

            job.Status = "Queued";
        }

        Raise(job, ChangeKind.Updated);
        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            _cancellations[jobId] = cts;
        }

        _ = Task.Run(() => RunAsync(job, new DownloadOptions(), cts.Token));
    }

    public void Cancel(string jobId)
    {
        Update(jobId, job =>
        {
            if (job.Status is "Running" or "Queued" or "Paused")
            {
                job.Status = "Canceled";
                CancelToken(jobId);
            }
        });
    }

    public void Retry(string jobId)
    {
        DownloadJob? job;
        lock (_gate)
        {
            job = _jobs.FirstOrDefault(j => string.Equals(j.Id, jobId, StringComparison.OrdinalIgnoreCase));
            if (job == null || job.Status is "Running" or "Queued")
            {
                return;
            }

            job.Status = "Queued";
            job.ErrorMessage = "";
        }

        Raise(job, ChangeKind.Updated);
        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            _cancellations[jobId] = cts;
        }

        _ = Task.Run(() => RunAsync(job, new DownloadOptions(), cts.Token));
    }

    private async Task RunAsync(DownloadJob job, DownloadOptions options, CancellationToken ct)
    {
        try
        {
            SetStatus(job, "Running");
            ValidateFreeSpace(job.FinalPath, MaxDownloadBytes);

            AppConfig config = _config.Load();
            long existing = File.Exists(job.TempPath) ? new FileInfo(job.TempPath).Length : 0;
            var policy = new NetworkPolicy
            {
                AllowedHosts = config.UserAllowedHosts.ToArray(),
                MaxBytes = MaxDownloadBytes,
                SpeedLimitBytesPerSec = options.SpeedLimitBytesPerSec > 0
                    ? options.SpeedLimitBytesPerSec
                    : config.SpeedLimitBytesPerSec,
                StartOffset = existing,
                ETag = job.ETag,
                LastModified = job.LastModified
            };

            var progress = new Progress<DownloadProgress>(p =>
            {
                job.ReceivedBytes = p.ReceivedBytes;
                if (p.TotalBytes > 0)
                {
                    job.TotalBytes = p.TotalBytes;
                }

                job.SpeedBytesPerSec = p.SpeedBytesPerSec;
                Raise(job, ChangeKind.Updated);
            });

            await _gateway.DownloadToFileAsync(job.SourceUrl, job.TempPath, policy, progress, ct)
                .ConfigureAwait(false);

            string finalPath = ResolveConflict(job.FinalPath);
            File.Move(job.TempPath, finalPath, overwrite: false);
            job.FinalPath = finalPath;
            job.FileName = Path.GetFileName(finalPath);
            job.ReceivedBytes = new FileInfo(finalPath).Length;
            job.TotalBytes = job.ReceivedBytes;

            if (options.AutoImportToLibrary)
            {
                await _library.ImportPathsAsync(new[] { finalPath }, new Progress<ImportProgress>(), ct)
                    .ConfigureAwait(false);
                foreach (Track track in _library.Tracks)
                {
                    if (string.Equals(track.Path, finalPath, StringComparison.OrdinalIgnoreCase))
                    {
                        track.Origin = "Downloaded";
                        track.DownloadedAt = DateTimeOffset.Now;
                        track.SourceUrl = job.SourceUrl;
                    }
                }
            }

            job.Status = "Completed";
            job.CompletedAt = DateTimeOffset.Now;
            Raise(job, ChangeKind.Updated);
            AppendHistory(job);
        }
        catch (OperationCanceledException)
        {
            if (GetStatus(job) != "Canceled" && GetStatus(job) != "Paused")
            {
                SetStatus(job, "Paused");
            }
        }
        catch (Exception ex)
        {
            job.ErrorMessage = Friendly(ex);
            job.Status = "Failed";
            Raise(job, ChangeKind.Updated);
        }
        finally
        {
            lock (_gate)
            {
                if (_cancellations.TryGetValue(job.Id, out CancellationTokenSource? cts))
                {
                    cts.Dispose();
                    _cancellations.Remove(job.Id);
                }
            }
        }
    }

    private static string suggestedFileName(string url, string? preferred)
    {
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            return Path.GetFileName(preferred);
        }

        string name = "download";
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            string segment = Path.GetFileName(uri.LocalPath);
            if (!string.IsNullOrWhiteSpace(segment))
            {
                name = WebUtility.UrlDecode(segment);
            }
        }

        foreach (char c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        return string.IsNullOrWhiteSpace(name) ? "download" : name;
    }

    internal static string ResolveConflict(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }

        string directory = Path.GetDirectoryName(path) ?? "";
        string stem = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);
        for (int i = 2; i < 1000; i++)
        {
            string candidate = Path.Combine(directory, stem + " (" + i.ToString() + ")" + extension);
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, stem + " (" + Guid.NewGuid().ToString("N") + ")" + extension);
    }

    private static void ValidateFreeSpace(string path, long required)
    {
        string? root = Path.GetPathRoot(Path.GetFullPath(path));
        if (string.IsNullOrEmpty(root))
        {
            return;
        }

        try
        {
            var drive = new DriveInfo(root);
            if (drive.IsReady && drive.AvailableFreeSpace < required)
            {
                throw new InvalidOperationException("磁盘可用空间不足，请更换保存位置。");
            }
        }
        catch (DriveNotFoundException)
        {
            throw new InvalidOperationException("保存位置不可用，请更换目录。");
        }
    }

    private void Update(string jobId, Action<DownloadJob> action)
    {
        DownloadJob? job;
        lock (_gate)
        {
            job = _jobs.FirstOrDefault(j => string.Equals(j.Id, jobId, StringComparison.OrdinalIgnoreCase));
            if (job == null)
            {
                return;
            }

            action(job);
        }

        Raise(job, ChangeKind.Updated);
    }

    private void SetStatus(DownloadJob job, string status)
    {
        job.Status = status;
        Raise(job, ChangeKind.Updated);
    }

    private string GetStatus(DownloadJob job)
    {
        lock (_gate)
        {
            return job.Status;
        }
    }

    private void CancelToken(string jobId)
    {
        lock (_gate)
        {
            if (_cancellations.TryGetValue(jobId, out CancellationTokenSource? cts))
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Already finished.
                }
            }
        }
    }

    private void AppendHistory(DownloadJob job)
    {
        try
        {
            AppHistory history = _history.Load();
            history.DownloadHistory.Insert(0, Clone(job));
            if (history.DownloadHistory.Count > HistoryStore.MaxEntriesPerList)
            {
                history.DownloadHistory.RemoveRange(
                    HistoryStore.MaxEntriesPerList,
                    history.DownloadHistory.Count - HistoryStore.MaxEntriesPerList);
            }

            _history.Save(history);
        }
        catch (Exception)
        {
            // History is best effort.
        }
    }

    private void Raise(DownloadJob job, ChangeKind kind)
    {
        JobChanged?.Invoke(this, new DownloadJobChangedEventArgs
        {
            JobId = job.Id,
            Kind = kind,
            Snapshot = Clone(job)
        });
    }

    private static DownloadJob Clone(DownloadJob j)
    {
        return new DownloadJob
        {
            Id = j.Id,
            SourceUrl = j.SourceUrl,
            FileName = j.FileName,
            FinalPath = j.FinalPath,
            TempPath = j.TempPath,
            Status = j.Status,
            ReceivedBytes = j.ReceivedBytes,
            TotalBytes = j.TotalBytes,
            SpeedBytesPerSec = j.SpeedBytesPerSec,
            RetryCount = j.RetryCount,
            ErrorMessage = j.ErrorMessage,
            ETag = j.ETag,
            LastModified = j.LastModified,
            CreatedAt = j.CreatedAt,
            CompletedAt = j.CompletedAt
        };
    }

    private static string Friendly(Exception ex)
    {
        return ex switch
        {
            NetworkGatewayException g => g.Message,
            IOException => "文件写入失败，请检查磁盘空间与权限。",
            UnauthorizedAccessException => "没有写入权限，请更换保存目录。",
            InvalidOperationException => ex.Message,
            _ => "下载失败，请稍后重试。"
        };
    }
}

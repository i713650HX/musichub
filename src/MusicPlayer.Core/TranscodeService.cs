using System.Diagnostics;
using System.Text;

namespace MusicPlayer.Core;

/// <summary>
/// FFmpeg-backed transcode queue. Arguments are passed as an array; no shell is involved.
/// </summary>
public sealed class TranscodeService : ITranscodeService
{
    private readonly object _gate = new object();
    private readonly List<TranscodeJob> _jobs = new List<TranscodeJob>();
    private readonly Dictionary<string, CancellationTokenSource> _cancellations =
        new Dictionary<string, CancellationTokenSource>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Process> _processes =
        new Dictionary<string, Process>(StringComparer.OrdinalIgnoreCase);
    private readonly IFFmpegRuntime _ffmpeg;
    private readonly ILibraryService _library;
    private readonly IConfigStore _config;
    private readonly IHistoryStore _history;

    private static readonly TranscodePreset[] DefaultPresets =
    {
        new TranscodePreset { Id = "mp3-192", Name = "MP3 192 kbps", OutputFormat = "Mp3", BitrateKbps = 192 },
        new TranscodePreset { Id = "flac", Name = "FLAC lossless", OutputFormat = "Flac" },
        new TranscodePreset { Id = "wav", Name = "WAV PCM", OutputFormat = "Wav" },
        new TranscodePreset { Id = "m4a-192", Name = "M4A 192 kbps", OutputFormat = "M4A", BitrateKbps = 192 },
        new TranscodePreset { Id = "aac-192", Name = "AAC 192 kbps", OutputFormat = "Aac", BitrateKbps = 192 },
        new TranscodePreset { Id = "ogg-160", Name = "OGG 160 kbps", OutputFormat = "Ogg", BitrateKbps = 160 }
    };

    public TranscodeService(
        IFFmpegRuntime ffmpeg,
        ILibraryService library,
        IConfigStore config,
        IHistoryStore history)
    {
        _ffmpeg = ffmpeg ?? throw new ArgumentNullException(nameof(ffmpeg));
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _history = history ?? throw new ArgumentNullException(nameof(history));
    }

    public event EventHandler<TranscodeJobChangedEventArgs>? JobChanged;

    public IReadOnlyList<TranscodeJob> Jobs
    {
        get
        {
            lock (_gate)
            {
                return _jobs.Select(Clone).ToList();
            }
        }
    }

    public IReadOnlyList<TranscodePreset> Presets
    {
        get
        {
            var list = DefaultPresets.ToList();
            list.AddRange(_config.Load().CustomPresets ?? new List<TranscodePreset>());
            return list;
        }
    }

    public Task<string> EnqueueAsync(string sourcePath, TranscodeOptions options, CancellationToken ct)
    {
        if (!_ffmpeg.EnsureExtractedAndVerified(out string? message))
        {
            throw new InvalidOperationException(message ?? "转码组件不可用。");
        }

        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            throw new InvalidOperationException("源文件不存在。");
        }

        TranscodeOptions effective = options ?? new TranscodeOptions();
        TranscodePreset? preset = Presets.FirstOrDefault(p =>
            string.Equals(p.Id, effective.PresetId, StringComparison.OrdinalIgnoreCase));
        string format = string.IsNullOrWhiteSpace(effective.OutputFormat)
            ? (preset?.OutputFormat ?? "Mp3")
            : effective.OutputFormat;

        Track? source = _library.Tracks.FirstOrDefault(t =>
            string.Equals(t.Path, sourcePath, StringComparison.OrdinalIgnoreCase));
        string title = source?.Title ?? Path.GetFileNameWithoutExtension(sourcePath);
        string artist = source?.Artist ?? "";
        string album = source?.Album ?? "";
        DateTimeOffset date = source?.DownloadedAt ?? DateTimeOffset.Now;

        string outputDirectory = string.IsNullOrWhiteSpace(effective.OutputDirectory)
            ? _config.Load().TranscodeOutputDirectory
            : effective.OutputDirectory;
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            outputDirectory = Path.GetDirectoryName(sourcePath) ?? AppContext.BaseDirectory;
        }

        Directory.CreateDirectory(outputDirectory);
        string fileStem = NamingTemplate.Render(
            effective.NamingTemplate, title, artist, album, effective.Index, date);
        string finalPath = ResolveConflict(Path.Combine(outputDirectory, fileStem + "." + format.ToLowerInvariant()));

        var job = new TranscodeJob
        {
            Id = Guid.NewGuid().ToString("N"),
            SourcePath = sourcePath,
            FileName = Path.GetFileName(sourcePath),
            OutputPath = finalPath,
            TempOutputPath = finalPath + ".part",
            Status = "Queued",
            PresetId = effective.PresetId,
            OutputFormat = format,
            TotalDuration = source?.Duration ?? TimeSpan.Zero,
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

    public void Cancel(string jobId)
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
                    // Already done.
                }
            }

            if (_processes.TryGetValue(jobId, out Process? process))
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (Exception)
                {
                    // Best effort.
                }
            }

            TranscodeJob? job = _jobs.FirstOrDefault(j =>
                string.Equals(j.Id, jobId, StringComparison.OrdinalIgnoreCase));
            if (job != null && job.Status is "Queued" or "Running")
            {
                job.Status = "Canceled";
                Raise(job, ChangeKind.Updated);
            }
        }

        try
        {
            lock (_gate)
            {
                TranscodeJob? job = _jobs.FirstOrDefault(j =>
                    string.Equals(j.Id, jobId, StringComparison.OrdinalIgnoreCase));
                if (job != null && File.Exists(job.TempOutputPath))
                {
                    File.Delete(job.TempOutputPath);
                }
            }
        }
        catch (Exception)
        {
            // Best effort cleanup.
        }
    }

    private async Task RunAsync(TranscodeJob job, TranscodeOptions options, CancellationToken ct)
    {
        try
        {
            job.Status = "Running";
            Raise(job, ChangeKind.Updated);

            string arguments = _ffmpeg.BuildArgument(job, job.SourcePath, job.TempOutputPath);
            string? exePath = _ffmpeg is FfmpegRuntime runtime ? runtime.ExtractedPath : null;
            if (string.IsNullOrEmpty(exePath))
            {
                throw new InvalidOperationException("转码组件未就绪。");
            }

            var start = new ProcessStartInfo(exePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string argument in SplitArguments(arguments))
            {
                start.ArgumentList.Add(argument);
            }

            using var process = new Process { StartInfo = start };
            lock (_gate)
            {
                _processes[job.Id] = process;
            }

            process.Start();
            Task stdout = ConsumeAsync(process.StandardOutput, job, ct);
            Task stderr = ConsumeAsync(process.StandardError, null, ct);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException("转码失败，请检查源文件是否可解码。");
            }

            string finalPath = ResolveConflict(job.OutputPath);
            File.Move(job.TempOutputPath, finalPath, overwrite: false);
            job.OutputPath = finalPath;
            job.Progress01 = 1d;
            if (options.DeleteSourceOnSuccess)
            {
                try
                {
                    File.Delete(job.SourcePath);
                }
                catch (Exception)
                {
                    // Source deletion is best effort after a successful transcode.
                }
            }

            job.Status = "Completed";
            job.CompletedAt = DateTimeOffset.Now;
            Raise(job, ChangeKind.Updated);
            AppendHistory(job);
        }
        catch (OperationCanceledException)
        {
            job.Status = "Canceled";
            Raise(job, ChangeKind.Updated);
        }
        catch (Exception ex)
        {
            job.ErrorMessage = ex is InvalidOperationException i && i.Message.StartsWith("转码", StringComparison.Ordinal)
                ? i.Message
                : "转码失败，请稍后重试。";
            job.Status = "Failed";
            Raise(job, ChangeKind.Updated);
        }
        finally
        {
            lock (_gate)
            {
                _processes.Remove(job.Id);
                if (_cancellations.TryGetValue(job.Id, out CancellationTokenSource? cts))
                {
                    cts.Dispose();
                    _cancellations.Remove(job.Id);
                }
            }
        }
    }

    private async Task ConsumeAsync(StreamReader reader, TranscodeJob? job, CancellationToken ct)
    {
        string? line;
        while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
        {
            if (job == null || !line.StartsWith("out_time_ms=", StringComparison.Ordinal))
            {
                continue;
            }

            if (long.TryParse(line.Substring("out_time_ms=".Length), out long microseconds)
                && job.TotalDuration > TimeSpan.Zero)
            {
                TimeSpan processed = TimeSpan.FromMilliseconds(microseconds / 1000d);
                job.ProcessedDuration = processed;
                job.Progress01 = Math.Clamp(processed / job.TotalDuration, 0d, 1d);
                RaiseProgress(job);
            }
        }

        _ = ct;
    }

    private void RaiseProgress(TranscodeJob job)
    {
        // Progress is delivered through the same event with an Updated change kind.
        JobChanged?.Invoke(this, new TranscodeJobChangedEventArgs
        {
            JobId = job.Id,
            Kind = ChangeKind.Updated,
            Snapshot = Clone(job)
        });
    }

    internal static string[] SplitArguments(string arguments)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        foreach (char c in arguments ?? string.Empty)
        {
            if (c == '"')
            {
                quoted = !quoted;
                continue;
            }

            if (c == ' ' && !quoted)
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result.ToArray();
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

    private void AppendHistory(TranscodeJob job)
    {
        try
        {
            AppHistory history = _history.Load();
            history.TranscodeHistory.Insert(0, Clone(job));
            if (history.TranscodeHistory.Count > HistoryStore.MaxEntriesPerList)
            {
                history.TranscodeHistory.RemoveRange(
                    HistoryStore.MaxEntriesPerList,
                    history.TranscodeHistory.Count - HistoryStore.MaxEntriesPerList);
            }

            _history.Save(history);
        }
        catch (Exception)
        {
            // Best effort.
        }
    }

    private void Raise(TranscodeJob job, ChangeKind kind)
    {
        JobChanged?.Invoke(this, new TranscodeJobChangedEventArgs
        {
            JobId = job.Id,
            Kind = kind,
            Snapshot = Clone(job)
        });
    }

    private static TranscodeJob Clone(TranscodeJob j)
    {
        return new TranscodeJob
        {
            Id = j.Id,
            SourcePath = j.SourcePath,
            FileName = j.FileName,
            OutputPath = j.OutputPath,
            TempOutputPath = j.TempOutputPath,
            Status = j.Status,
            PresetId = j.PresetId,
            OutputFormat = j.OutputFormat,
            Progress01 = j.Progress01,
            ProcessedDuration = j.ProcessedDuration,
            TotalDuration = j.TotalDuration,
            ErrorMessage = j.ErrorMessage,
            CreatedAt = j.CreatedAt,
            CompletedAt = j.CompletedAt
        };
    }
}

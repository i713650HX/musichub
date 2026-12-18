using System.Diagnostics;
using System.Threading.Channels;

namespace MusicPlayer.Core;

/// <summary>
/// Bounded-channel importer. One producer walks folders, up to four workers parse files,
/// and the library is replaced exactly once at the end.
/// </summary>
public sealed class ImportCoordinator
{
    private const int ChannelCapacity = 64;
    private const int ProgressEveryN = 25;
    private const int ProgressEveryMs = 100;

    private readonly ILibraryService _library;
    private readonly AppLogger _logger;

    public ImportCoordinator(ILibraryService library, AppLogger? logger = null)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _logger = logger ?? new AppLogger();
    }

    public async Task<ImportResult> ImportAsync(
        IEnumerable<string>? paths,
        IProgress<ImportProgress>? progress,
        CancellationToken ct)
    {
        var messages = new List<string>();
        var discovered = new List<string>();

        foreach (string input in paths ?? Enumerable.Empty<string>())
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(input))
            {
                continue;
            }

            try
            {
                if (Directory.Exists(input))
                {
                    var options = new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        AttributesToSkip = 0
                    };
                    discovered.AddRange(Directory.EnumerateFiles(input, "*", options));
                    WarnIfInaccessible(input, messages);
                }
                else if (File.Exists(input))
                {
                    discovered.Add(input);
                }
                else
                {
                    messages.Add("路径不存在，已跳过：" + input);
                }
            }
            catch (UnauthorizedAccessException)
            {
                messages.Add("部分文件夹无访问权限，已跳过。");
            }
            catch (Exception ex)
            {
                _logger.Warn("path enumeration failed: " + ex.GetType().Name);
                messages.Add("无法访问路径，已跳过：" + input);
            }
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<string>();
        foreach (string file in discovered)
        {
            string normalized = PathIdentity.Normalize(file);
            if (FormatSniffer.IsSupportedExtension(file) && seenPaths.Add(normalized))
            {
                candidates.Add(file);
            }
        }

        int ignoredExtensions = discovered.Count - candidates.Count;
        var counters = new ImportCounters
        {
            Skipped = ignoredExtensions
        };

        if (candidates.Count == 0)
        {
            progress?.Report(new ImportProgress
            {
                Processed = 0,
                Total = 0,
                Added = counters.Added,
                Skipped = counters.Skipped,
                CurrentPath = string.Empty
            });
            messages.Add("该文件夹内没有可播放的音频文件。");
            return new ImportResult(counters.Added, counters.Skipped, messages);
        }

        var seed = new Dictionary<string, Track>(StringComparer.OrdinalIgnoreCase);
        foreach (Track existing in _library.Tracks)
        {
            seed[existing.Id] = Clone(existing);
        }

        var stateGate = new object();
        var clock = Stopwatch.StartNew();
        int lastReported = 0;
        long lastReportMs = 0;

        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(ChannelCapacity)
        {
            SingleReader = false,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait
        });

        Task producer = Task.Run(async () =>
        {
            try
            {
                foreach (string file in candidates)
                {
                    ct.ThrowIfCancellationRequested();
                    await channel.Writer.WriteAsync(file, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                _logger.Info("import producer canceled");
            }
            finally
            {
                channel.Writer.TryComplete();
            }
        }, ct);

        int workerCount = Math.Min(Environment.ProcessorCount, 4);
        var workers = new Task[workerCount];
        for (int i = 0; i < workerCount; i++)
        {
            workers[i] = Task.Run(async () =>
            {
                await foreach (string file in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    ProcessOne(file, seed, counters, stateGate);

                    int currentProcessed;
                    bool shouldReport;
                    int snapshotAdded;
                    int snapshotSkipped;
                    lock (stateGate)
                    {
                        counters.Processed++;
                        currentProcessed = counters.Processed;
                        snapshotAdded = counters.Added;
                        snapshotSkipped = counters.Skipped;
                        long elapsed = clock.ElapsedMilliseconds;
                        shouldReport = currentProcessed - lastReported >= ProgressEveryN
                            || elapsed - lastReportMs >= ProgressEveryMs;
                        if (shouldReport)
                        {
                            lastReported = currentProcessed;
                            lastReportMs = elapsed;
                        }
                    }

                    if (shouldReport)
                    {
                        progress?.Report(new ImportProgress
                        {
                            Processed = currentProcessed,
                            Total = candidates.Count,
                            Added = snapshotAdded,
                            Skipped = snapshotSkipped,
                            CurrentPath = file
                        });
                    }
                }
            }, ct);
        }

        try
        {
            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.Info("import workers canceled");
        }

        await producer.ConfigureAwait(false);

        List<Track> finalTracks;
        lock (stateGate)
        {
            finalTracks = seed.Values.ToList();
        }

        if (counters.Added > 0 || counters.Updated > 0)
        {
            _library.Replace(finalTracks);
        }

        if (counters.Updated > 0)
        {
            messages.Add("已更新 " + counters.Updated.ToString() + " 个已存在曲目的元数据。");
        }

        if (counters.Unreadable > 0)
        {
            messages.Add("有 " + counters.Unreadable.ToString() + " 个文件无法读取，已标记为不可读。");
        }

        progress?.Report(new ImportProgress
        {
            Processed = candidates.Count,
            Total = candidates.Count,
            Added = counters.Added,
            Skipped = counters.Skipped,
            CurrentPath = string.Empty
        });

        return new ImportResult(counters.Added, counters.Skipped, messages);
    }

    private void ProcessOne(
        string file,
        Dictionary<string, Track> seed,
        ImportCounters counters,
        object stateGate)
    {
        string id = PathIdentity.ComputeId(file);
        string format = Path.GetExtension(file).TrimStart('.').ToUpperInvariant();
        AudioFormatKind kind = FormatSniffer.Detect(file);

        Track parsed;
        try
        {
            parsed = new Track
            {
                Id = id,
                Path = file,
                FileName = Path.GetFileName(file),
                Format = format,
                SizeBytes = SafeLength(file),
                Status = kind == AudioFormatKind.Unsupported ? TrackStatus.Unsupported : TrackStatus.Ready
            };

            if (kind == AudioFormatKind.Unsupported)
            {
                parsed.StatusMessage = "文件格式不受支持或内容无效。";
            }
            else
            {
                TrackMetadata metadata = MetadataReader.Read(file, kind);
                parsed.Title = metadata.Title;
                parsed.Artist = metadata.Artist;
                parsed.Album = metadata.Album;
                parsed.Duration = metadata.Duration;
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("file parse failed: " + ex.GetType().Name);
            parsed = new Track
            {
                Id = id,
                Path = file,
                FileName = Path.GetFileName(file),
                Format = format,
                SizeBytes = 0,
                Status = TrackStatus.Unreadable,
                StatusMessage = "文件无法读取。"
            };
        }

        lock (stateGate)
        {
            if (seed.TryGetValue(id, out Track? existing))
            {
                existing.Path = parsed.Path;
                existing.FileName = parsed.FileName;
                existing.Title = parsed.Title;
                existing.Artist = parsed.Artist;
                existing.Album = parsed.Album;
                existing.Duration = parsed.Duration;
                existing.Format = parsed.Format;
                existing.SizeBytes = parsed.SizeBytes;
                existing.Status = parsed.Status;
                existing.StatusMessage = parsed.StatusMessage;
                // IsFavorite is intentionally preserved.
                counters.Skipped++;
                counters.Updated++;
                if (parsed.Status == TrackStatus.Unreadable)
                {
                    counters.Unreadable++;
                }
            }
            else
            {
                seed[id] = parsed;
                counters.Added++;
                if (parsed.Status == TrackStatus.Unreadable)
                {
                    counters.Unreadable++;
                }
            }
        }
    }

    private static long SafeLength(string file)
    {
        try
        {
            return new FileInfo(file).Length;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static Track Clone(Track source)
    {
        return new Track
        {
            Id = source.Id,
            Path = source.Path,
            FileName = source.FileName,
            Title = source.Title,
            Artist = source.Artist,
            Album = source.Album,
            Duration = source.Duration,
            Format = source.Format,
            SizeBytes = source.SizeBytes,
            IsFavorite = source.IsFavorite,
            Status = source.Status,
            StatusMessage = source.StatusMessage
        };
    }

    private static void WarnIfInaccessible(string root, List<string> messages)
    {
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = false,
                AttributesToSkip = 0
            };
            using IEnumerator<string> enumerator = Directory
                .EnumerateDirectories(root, "*", options)
                .GetEnumerator();
            enumerator.MoveNext();
        }
        catch (UnauthorizedAccessException)
        {
            messages.Add("部分文件夹无访问权限，已跳过。");
        }
        catch (IOException)
        {
            messages.Add("部分文件夹无法访问，已跳过。");
        }
        catch (Exception)
        {
            // Best-effort hint only.
        }
    }

    private sealed class ImportCounters
    {
        public int Processed;
        public int Added;
        public int Skipped;
        public int Updated;
        public int Unreadable;
    }
}

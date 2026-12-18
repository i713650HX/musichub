namespace MusicPlayer.Core;

/// <summary>
/// Core-side lazy service locator. Constructing any service here does not touch the
/// network, FFmpeg, or plugin assemblies.
/// </summary>
public static class AppServices
{
    private static readonly object Gate = new object();

    private static IConfigStore? _config;
    private static IHistoryStore? _history;
    private static IComplianceService? _compliance;
    private static INetworkGateway? _gateway;
    private static IPluginManager? _plugins;
    private static IFFmpegRuntime? _ffmpeg;
    private static IDownloadService? _downloads;
    private static ITranscodeService? _transcodes;
    private static IOnlinePlaybackService? _online;
    private static IOnlineSearchService? _onlineSearch;
    private static ICoverCache? _covers;
    private static LibraryService? _library;
    private static IQueueService? _queue;
    private static IPlaybackEngine? _playback;

    /// <summary>
    /// Optional injection point so UI-owned library/queue/playback instances are shared.
    /// Call once at startup before any service property is read.
    /// </summary>
    public static void Configure(LibraryService library, IQueueService queue, IPlaybackEngine playback)
    {
        lock (Gate)
        {
            _library = library;
            _queue = queue;
            _playback = playback;
        }
    }

    public static AppConfig Config => ConfigStore.Load();

    public static IConfigStore ConfigStore
    {
        get
        {
            lock (Gate)
            {
                return _config ??= new ConfigStore();
            }
        }
    }

    public static IHistoryStore HistoryStore
    {
        get
        {
            lock (Gate)
            {
                return _history ??= new HistoryStore();
            }
        }
    }

    public static IComplianceService Compliance
    {
        get
        {
            lock (Gate)
            {
                return _compliance ??= new ComplianceService(ConfigStore);
            }
        }
    }

    public static INetworkGateway Network
    {
        get
        {
            lock (Gate)
            {
                return _gateway ??= new NetworkGateway();
            }
        }
    }

    public static IPluginManager PluginManager
    {
        get
        {
            lock (Gate)
            {
                return _plugins ??= new PluginManager(Compliance, ConfigStore);
            }
        }
    }

    public static IFFmpegRuntime Ffmpeg
    {
        get
        {
            lock (Gate)
            {
                return _ffmpeg ??= new FfmpegRuntime();
            }
        }
    }

    public static LibraryService SharedLibrary
    {
        get
        {
            lock (Gate)
            {
                return _library ??= new LibraryService();
            }
        }
    }

    public static IQueueService SharedQueue
    {
        get
        {
            lock (Gate)
            {
                return _queue ??= new QueueService();
            }
        }
    }

    public static IPlaybackEngine SharedPlayback
    {
        get
        {
            lock (Gate)
            {
                return _playback ??= new PlaybackEngine(SharedLibrary, SharedQueue);
            }
        }
    }

    public static IDownloadService Downloads
    {
        get
        {
            lock (Gate)
            {
                return _downloads ??= new DownloadService(
                    Network, Compliance, ConfigStore, HistoryStore, SharedLibrary, Ffmpeg);
            }
        }
    }

    public static ITranscodeService Transcodes
    {
        get
        {
            lock (Gate)
            {
                return _transcodes ??= new TranscodeService(
                    Ffmpeg, SharedLibrary, ConfigStore, HistoryStore);
            }
        }
    }

    public static IOnlinePlaybackService Online
    {
        get
        {
            lock (Gate)
            {
                return _online ??= new OnlinePlaybackService(
                    Network, Compliance, SharedLibrary, SharedQueue, SharedPlayback, ConfigStore);
            }
        }
    }

    public static ICoverCache Covers
    {
        get
        {
            lock (Gate)
            {
                return _covers ??= new CoverCache(Network, ConfigStore);
            }
        }
    }

    public static IOnlineSearchService OnlineSearch
    {
        get
        {
            lock (Gate)
            {
                return _onlineSearch ??= new OnlineSearchService(
                    PluginManager, Network, ConfigStore, Online,
                    SharedLibrary, SharedQueue, SharedPlayback, Ffmpeg, Downloads);
            }
        }
    }
}

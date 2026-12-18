using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusicPlayer.Core;

/// <summary>
/// JSON state store with tmp - backup - move atomic write and corruption quarantine.
/// </summary>
public sealed class StateStore : IStateStore
{
    private const string AppFolderName = "YoMusicPlayer";
    private const string StateFileName = "state.json";
    private const string BackupFileName = "state.bak.json";
    private const string TempFileName = "state.tmp.json";

    private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _gate = new object();
    private readonly string _stateFilePath;
    private readonly string _directory;
    private readonly string _backupPath;
    private readonly string _v1BackupPath;
    private readonly string _tempPath;
    private readonly AppLogger _logger;

    public StateStore()
        : this(DefaultStateFilePath(), null)
    {
    }

    public StateStore(string stateFilePath)
        : this(stateFilePath, null)
    {
    }

    public StateStore(string stateFilePath, AppLogger? logger)
    {
        _stateFilePath = string.IsNullOrWhiteSpace(stateFilePath)
            ? DefaultStateFilePath()
            : Path.GetFullPath(stateFilePath);
        _directory = Path.GetDirectoryName(_stateFilePath) ?? AppContext.BaseDirectory;
        _backupPath = Path.Combine(_directory, BackupFileName);
        _v1BackupPath = Path.Combine(_directory, "state.v1.bak.json");
        _tempPath = Path.Combine(_directory, TempFileName);
        _logger = logger ?? new AppLogger(Path.Combine(_directory, "logs"));
    }

    public string StateFilePath => _stateFilePath;

    /// <summary>
    /// Chinese hint produced by Load when a file was quarantined or rejected.
    /// </summary>
    public string? LastLoadMessage { get; private set; }

    public AppState Load()
    {
        lock (_gate)
        {
            LastLoadMessage = null;
            string[] candidates = { _stateFilePath, _backupPath };
            var failedPaths = new List<string>();

            foreach (string path in candidates)
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                try
                {
                    string json = File.ReadAllText(path, new UTF8Encoding(false));
                    if (path == _stateFilePath)
                    {
                        BackupV1IfNeeded(json);
                    }

                    AppState? state = JsonSerializer.Deserialize<AppState>(json, SerializerOptions);
                    if (state == null)
                    {
                        throw new JsonException("state payload is null");
                    }

                    return JsonMigrator.Migrate(state);
                }
                catch (UnsupportedSchemaVersionException ex)
                {
                    _logger.Warn("state schema too new: " + ex.Version.ToString());
                    TryCopy(path, _backupPath);
                    LastLoadMessage = "状态文件版本过新，已备份并从空状态启动。";
                    return AppState.CreateEmpty();
                }
                catch (Exception ex)
                {
                    _logger.Warn("state load failed: " + ex.GetType().Name);
                    failedPaths.Add(path);
                }
            }

            foreach (string path in failedPaths)
            {
                Quarantine(path);
            }

            if (failedPaths.Count > 0)
            {
                LastLoadMessage = "状态文件损坏，已隔离并从空状态启动。";
            }

            return AppState.CreateEmpty();
        }
    }

    public void Save(AppState state)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(_directory);
                string json = JsonSerializer.Serialize(
                    FilterEphemeral(state ?? AppState.CreateEmpty()),
                    SerializerOptions);
                byte[] bytes = new UTF8Encoding(false).GetBytes(json);

                using (var stream = new FileStream(_tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                if (File.Exists(_stateFilePath))
                {
                    TryCopy(_stateFilePath, _backupPath);
                }

                File.Move(_tempPath, _stateFilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                _logger.Error("state save failed: " + ex.GetType().Name);
                try
                {
                    if (File.Exists(_tempPath))
                    {
                        File.Delete(_tempPath);
                    }
                }
                catch (Exception)
                {
                    // Best effort cleanup only.
                }
            }
        }
    }

    private void BackupV1IfNeeded(string json)
    {
        if (File.Exists(_v1BackupPath))
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            int version = 0;
            if (document.RootElement.TryGetProperty("schemaVersion", out JsonElement v)
                || document.RootElement.TryGetProperty("SchemaVersion", out v))
            {
                version = v.GetInt32();
            }

            if (version < JsonMigrator.CurrentSchemaVersion)
            {
                File.Copy(_stateFilePath, _v1BackupPath, overwrite: false);
                _logger.Info("state v1 backup created");
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("state v1 backup failed: " + ex.GetType().Name);
        }
    }

    private static AppState FilterEphemeral(AppState state)
    {
        var copy = new AppState
        {
            SchemaVersion = state.SchemaVersion,
            CurrentTrackId = state.CurrentTrackId,
            PositionSeconds = state.PositionSeconds,
            Volume = state.Volume,
            Muted = state.Muted,
            PlayMode = state.PlayMode,
            FavoritesOnlyFilter = state.FavoritesOnlyFilter,
            SelectedTab = state.SelectedTab,
            Plugins = state.Plugins ?? new List<PluginDescriptor>(),
            ActiveDownloads = state.ActiveDownloads ?? new List<DownloadJob>(),
            ActiveTranscodes = state.ActiveTranscodes ?? new List<TranscodeJob>()
        };

        List<Track> library = state.Library ?? new List<Track>();
        var ephemeralIds = new HashSet<string>(
            library.Where(track => track != null && track.IsEphemeral).Select(track => track.Id),
            StringComparer.OrdinalIgnoreCase);

        copy.Library = library.Where(track => track != null && !track.IsEphemeral).ToList();
        copy.Queue = (state.Queue ?? new List<string>())
            .Where(id => !string.IsNullOrEmpty(id) && !ephemeralIds.Contains(id))
            .ToList();

        if (state.CurrentTrackId != null && ephemeralIds.Contains(state.CurrentTrackId))
        {
            copy.CurrentTrackId = null;
            copy.PositionSeconds = 0d;
        }

        return copy;
    }

    private static string DefaultStateFilePath()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, AppFolderName, StateFileName);
    }

    private void TryCopy(string source, string destination)
    {
        try
        {
            File.Copy(source, destination, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.Warn("state backup failed: " + ex.GetType().Name);
        }
    }

    private void Quarantine(string path)
    {
        try
        {
            string stamp = DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            string target = Path.Combine(_directory, "state.corrupt-" + stamp + ".json");
            int suffix = 1;
            while (File.Exists(target))
            {
                target = Path.Combine(
                    _directory,
                    "state.corrupt-" + stamp + "-" + suffix.ToString(CultureInfo.InvariantCulture) + ".json");
                suffix++;
            }

            File.Move(path, target, overwrite: false);
        }
        catch (Exception ex)
        {
            _logger.Warn("state quarantine failed: " + ex.GetType().Name);
        }
    }
}

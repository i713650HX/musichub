using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusicPlayer.Core;

public sealed class ConfigStore : IConfigStore
{
    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _gate = new object();

    public ConfigStore()
        : this(DefaultPath("config.json"))
    {
    }

    public ConfigStore(string configFilePath)
    {
        ConfigFilePath = string.IsNullOrWhiteSpace(configFilePath)
            ? DefaultPath("config.json")
            : Path.GetFullPath(configFilePath);
    }

    public string ConfigFilePath { get; }

    public AppConfig Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(ConfigFilePath))
                {
                    return new AppConfig();
                }

                string json = File.ReadAllText(ConfigFilePath, new UTF8Encoding(false));
                AppConfig? config = JsonSerializer.Deserialize<AppConfig>(json, Options);
                return WithDefaults(config);
            }
            catch (Exception)
            {
                return new AppConfig();
            }
        }
    }

    public void Save(AppConfig config)
    {
        lock (_gate)
        {
            try
            {
                string? directory = Path.GetDirectoryName(ConfigFilePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                AppConfig effective = WithDefaults(config);
                string json = JsonSerializer.Serialize(effective, Options);
                string temp = ConfigFilePath + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                File.Move(temp, ConfigFilePath, overwrite: true);
            }
            catch (Exception)
            {
                // Configuration save is best effort; never crash the UI on exit.
            }
        }
    }

    internal static AppConfig WithDefaults(AppConfig? config)
    {
        AppConfig result = config ?? new AppConfig();
        result.Search ??= new SearchConfig();
        result.OnlineAudio ??= new OnlineAudioConfig();
        result.Cover ??= new CoverConfig();
        result.Ui ??= new UiConfig();
        result.UserAllowedHosts ??= new List<string>();
        result.CustomPresets ??= new List<TranscodePreset>();
        result.SelectedPluginIds ??= new List<string>();
        result.SearchHistory ??= new List<string>();
        if (result.SearchHistory.Count > 50)
        {
            result.SearchHistory = result.SearchHistory.Take(50).ToList();
        }

        return result;
    }

    internal static string DefaultPath(string fileName)
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, "YoMusicPlayer", fileName);
    }
}

public sealed class HistoryStore : IHistoryStore
{
    public const int MaxEntriesPerList = 200;

    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _gate = new object();

    public HistoryStore()
        : this(ConfigStore.DefaultPath("history.json"))
    {
    }

    public HistoryStore(string historyFilePath)
    {
        HistoryFilePath = string.IsNullOrWhiteSpace(historyFilePath)
            ? ConfigStore.DefaultPath("history.json")
            : Path.GetFullPath(historyFilePath);
    }

    public string HistoryFilePath { get; }

    public AppHistory Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(HistoryFilePath))
                {
                    return new AppHistory();
                }

                string json = File.ReadAllText(HistoryFilePath, new UTF8Encoding(false));
                AppHistory? history = JsonSerializer.Deserialize<AppHistory>(json, Options);
                return history ?? new AppHistory();
            }
            catch (Exception)
            {
                return new AppHistory();
            }
        }
    }

    public void Save(AppHistory history)
    {
        lock (_gate)
        {
            try
            {
                string? directory = Path.GetDirectoryName(HistoryFilePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                history ??= new AppHistory();
                if (history.DownloadHistory.Count > MaxEntriesPerList)
                {
                    history.DownloadHistory = history.DownloadHistory
                        .Take(MaxEntriesPerList)
                        .ToList();
                }

                if (history.TranscodeHistory.Count > MaxEntriesPerList)
                {
                    history.TranscodeHistory = history.TranscodeHistory
                        .Take(MaxEntriesPerList)
                        .ToList();
                }

                string json = JsonSerializer.Serialize(history, Options);
                File.WriteAllText(HistoryFilePath, json, new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // History save is best effort.
            }
        }
    }
}

namespace MusicPlayer.Core;

public sealed class AppState
{
    public int SchemaVersion { get; set; } = 2;
    public List<Track> Library { get; set; } = new List<Track>();
    public List<string> Queue { get; set; } = new List<string>();
    public string? CurrentTrackId { get; set; }
    public double PositionSeconds { get; set; }
    public double Volume { get; set; } = 0.8d;
    public bool Muted { get; set; }
    public PlayMode PlayMode { get; set; } = PlayMode.Sequential;
    public bool FavoritesOnlyFilter { get; set; }
    public bool LyricsEnabled { get; set; } = true;
    public int SleepTimerMinutes { get; set; }

    // v2 additions.
    public List<PluginDescriptor> Plugins { get; set; } = new List<PluginDescriptor>();
    public List<DownloadJob> ActiveDownloads { get; set; } = new List<DownloadJob>();
    public List<TranscodeJob> ActiveTranscodes { get; set; } = new List<TranscodeJob>();
    public string SelectedTab { get; set; } = "Library";

    public static AppState CreateEmpty()
    {
        return new AppState();
    }
}

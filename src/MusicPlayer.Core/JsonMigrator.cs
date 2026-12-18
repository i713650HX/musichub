namespace MusicPlayer.Core;

public sealed class UnsupportedSchemaVersionException : Exception
{
    public UnsupportedSchemaVersionException(int version)
        : base("state schema version is newer than supported: " + version.ToString())
    {
        Version = version;
    }

    public int Version { get; }
}

/// <summary>
/// Schema upgrades for persisted state. Version 1 is the current schema.
/// </summary>
public static class JsonMigrator
{
    public const int CurrentSchemaVersion = 2;

    public static AppState Migrate(AppState? state)
    {
        if (state == null)
        {
            return AppState.CreateEmpty();
        }

        if (state.SchemaVersion > CurrentSchemaVersion)
        {
            throw new UnsupportedSchemaVersionException(state.SchemaVersion);
        }

        if (state.Library == null)
        {
            state.Library = new List<Track>();
        }

        if (state.Queue == null)
        {
            state.Queue = new List<string>();
        }

        if (double.IsNaN(state.Volume) || double.IsInfinity(state.Volume))
        {
            state.Volume = 0.8d;
        }

        state.Volume = Math.Clamp(state.Volume, 0d, 1d);
        if (double.IsNaN(state.PositionSeconds) || state.PositionSeconds < 0d)
        {
            state.PositionSeconds = 0d;
        }

        state.Plugins ??= new List<PluginDescriptor>();
        state.ActiveDownloads ??= new List<DownloadJob>();
        state.ActiveTranscodes ??= new List<TranscodeJob>();
        if (string.IsNullOrEmpty(state.SelectedTab))
        {
            state.SelectedTab = "Library";
        }

        foreach (Track track in state.Library)
        {
            if (track == null)
            {
                continue;
            }

            if (string.IsNullOrEmpty(track.Id))
            {
                track.Id = PathIdentity.ComputeId(track.Path);
            }

            if (string.IsNullOrEmpty(track.Format) && !string.IsNullOrEmpty(track.Path))
            {
                track.Format = Path.GetExtension(track.Path).TrimStart('.').ToUpperInvariant();
            }

            if (string.IsNullOrEmpty(track.Origin))
            {
                track.Origin = "LocalFile";
            }
        }

        state.SchemaVersion = CurrentSchemaVersion;
        return state;
    }
}

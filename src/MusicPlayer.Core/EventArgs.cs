namespace MusicPlayer.Core;

public sealed class LibraryChangedEventArgs : EventArgs
{
    public LibraryChangedEventArgs(ChangeKind kind, IReadOnlyList<string> trackIds)
    {
        Kind = kind;
        TrackIds = trackIds ?? Array.Empty<string>();
    }

    public ChangeKind Kind { get; }

    public IReadOnlyList<string> TrackIds { get; }
}

public sealed class PlaybackStateChangedEventArgs : EventArgs
{
    public PlaybackStateChangedEventArgs(
        PlaybackState state,
        string? currentTrackId,
        TimeSpan position,
        TimeSpan duration,
        float volume,
        bool muted,
        PlayMode mode)
    {
        State = state;
        CurrentTrackId = currentTrackId;
        Position = position;
        Duration = duration;
        Volume = volume;
        Muted = muted;
        Mode = mode;
    }

    public PlaybackState State { get; }
    public string? CurrentTrackId { get; }
    public TimeSpan Position { get; }
    public TimeSpan Duration { get; }
    public float Volume { get; }
    public bool Muted { get; }
    public PlayMode Mode { get; }
}

public sealed class PlaybackErrorEventArgs : EventArgs
{
    public PlaybackErrorEventArgs(string trackId, string message, string errorCode)
    {
        TrackId = trackId ?? string.Empty;
        Message = message ?? string.Empty;
        ErrorCode = errorCode ?? "UNKNOWN";
    }

    public string TrackId { get; }
    public string Message { get; }
    public string ErrorCode { get; }
}

public sealed class ImportProgress
{
    public int Processed { get; set; }
    public int Total { get; set; }
    public int Added { get; set; }
    public int Skipped { get; set; }
    public string CurrentPath { get; set; } = string.Empty;
}

public sealed class ImportResult
{
    public ImportResult()
    {
    }

    public ImportResult(int added, int skipped, IReadOnlyList<string>? messages = null)
    {
        Added = added;
        Skipped = skipped;
        Messages = messages ?? Array.Empty<string>();
    }

    public int Added { get; set; }
    public int Skipped { get; set; }
    public IReadOnlyList<string> Messages { get; set; } = Array.Empty<string>();
}

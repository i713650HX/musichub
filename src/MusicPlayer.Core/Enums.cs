namespace MusicPlayer.Core;

public enum TrackStatus
{
    Ready,
    Missing,
    Unreadable,
    Unsupported
}

public enum PlayMode
{
    Sequential,
    RepeatOne,
    RepeatAll,
    Shuffle
}

public enum PlaybackState
{
    Playing,
    Paused,
    Stopped
}

public enum QueueInsertPosition
{
    End,
    Next
}

public enum ChangeKind
{
    Added,
    Removed,
    Updated,
    Replaced
}

/// <summary>
/// Content kind resolved by FormatSniffer. Unsupported means the extension or the magic bytes are not playable.
/// </summary>
public enum ComplianceFeature
{
    Online,
    Download,
    Plugin
}

public enum PluginState
{
    Disabled,
    Enabled,
    Failed
}

public enum AudioFormatKind
{
    Unsupported,
    Mp3,
    Wav,
    Flac,
    OggVorbis,
    M4A,
    Mp4,
    Aac
}

namespace MusicPlayer.Core;

/// <summary>
/// Immutable-style view of the live player. The UI reads this instead of keeping its own copy.
/// </summary>
public sealed class PlaybackSnapshot
{
    public PlaybackState State { get; set; } = PlaybackState.Stopped;
    public string? CurrentTrackId { get; set; }
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; set; }
    public float Volume { get; set; } = 0.8f;
    public bool Muted { get; set; }
    public PlayMode Mode { get; set; } = PlayMode.Sequential;
}

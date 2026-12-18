namespace MusicPlayer.Core;

public sealed class Track
{
    public string Id { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string Album { get; set; } = string.Empty;
    public TimeSpan Duration { get; set; }
    public string Format { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool IsFavorite { get; set; }
    public TrackStatus Status { get; set; } = TrackStatus.Ready;
    public string? StatusMessage { get; set; }

    // v2 additions. Defaults keep v1 state files and callers unchanged.
    public string Origin { get; set; } = "LocalFile";
    public bool IsEphemeral { get; set; }
    public string? SourceUrl { get; set; }
    public DateTimeOffset? DownloadedAt { get; set; }
}

namespace MusicPlayer.Core;

public interface ILibraryService
{
    IReadOnlyList<Track> Tracks { get; }

    event EventHandler<LibraryChangedEventArgs> Changed;

    Task<ImportResult> ImportPathsAsync(
        IEnumerable<string> paths,
        IProgress<ImportProgress> progress,
        CancellationToken ct);

    void Replace(IEnumerable<Track> tracks);

    bool Remove(string trackId);

    int RemoveMissing();

    void SetFavorite(string trackId, bool value);

    IReadOnlyList<Track> Search(string keyword, bool favoritesOnly);
}

public interface IQueueService
{
    IReadOnlyList<string> TrackIds { get; }

    event EventHandler QueueChanged;

    void Enqueue(IEnumerable<string> ids, QueueInsertPosition pos);

    bool RemoveAt(int index);

    void Move(int fromIndex, int toIndex);

    void Clear();
}

public interface IPlaybackEngine : IDisposable
{
    event EventHandler<PlaybackStateChangedEventArgs> StateChanged;
    event EventHandler<PlaybackErrorEventArgs> Error;

    Task PlayAsync(string trackId, TimeSpan startAt);
    void Restore(string trackId, TimeSpan position);
    void Pause();
    void Resume();
    void Seek(TimeSpan position);
    void SetVolume(float volume01);
    void SetMuted(bool muted);
    void SetMode(PlayMode mode);
    void Next();
    void Previous();
    PlaybackSnapshot Snapshot { get; }
}

public interface IStateStore
{
    AppState Load();
    void Save(AppState state);
    string StateFilePath { get; }
}

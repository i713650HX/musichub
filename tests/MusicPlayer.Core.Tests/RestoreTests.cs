namespace MusicPlayer.Core.Tests;

public sealed class RestoreTests
{
    private const int LongWavSamples = 43 * 8000;

    [Fact]
    public void Restore_ValidTrack_SetsPausedSnapshotWithoutStartingOutput()
    {
        using var folder = new TempFolder();
        string path = folder.File("long.wav", Binary.WavWithSamples(LongWavSamples));
        var library = new LibraryService(new[]
        {
            new Track { Id = "t1", Path = path, Status = TrackStatus.Ready }
        });
        using var engine = new PlaybackEngine(library, new QueueService());
        engine.SetVolume(0.42f);
        engine.SetMuted(true);
        engine.SetMode(PlayMode.RepeatAll);

        var states = new List<PlaybackStateChangedEventArgs>();
        var errors = new List<PlaybackErrorEventArgs>();
        engine.StateChanged += (_, e) => states.Add(e);
        engine.Error += (_, e) => errors.Add(e);
        states.Clear();

        engine.Restore("t1", TimeSpan.FromSeconds(42.5));

        PlaybackSnapshot snapshot = engine.Snapshot;
        Assert.Equal(PlaybackState.Paused, snapshot.State);
        Assert.Equal("t1", snapshot.CurrentTrackId);
        Assert.Equal(42.5d, snapshot.Position.TotalSeconds, 1);
        Assert.True(snapshot.Duration > TimeSpan.Zero);
        Assert.Equal(0.42f, snapshot.Volume, 1);
        Assert.True(snapshot.Muted);
        Assert.Equal(PlayMode.RepeatAll, snapshot.Mode);
        Assert.True(engine.HasPreparedDecoderWithoutOutput);
        Assert.False(engine.IsOutputStarted);
        Assert.Empty(errors);
        Assert.Single(states);
        Assert.Equal(PlaybackState.Paused, states[0].State);
        Assert.Equal(42.5d, states[0].Position.TotalSeconds, 1);
    }

    [Fact]
    public void Restore_UnknownId_RaisesChineseError_AndStaysStopped()
    {
        using var engine = new PlaybackEngine(new LibraryService(), new QueueService());
        var errors = new List<PlaybackErrorEventArgs>();
        engine.Error += (_, e) => errors.Add(e);

        engine.Restore("not-there", TimeSpan.FromSeconds(1));

        Assert.Single(errors);
        Assert.Contains("未找到", errors[0].Message);
        Assert.Equal("TRACK_NOT_FOUND", errors[0].ErrorCode);
        Assert.Equal(PlaybackState.Stopped, engine.Snapshot.State);
    }

    [Fact]
    public void Restore_DeletedFile_RaisesError_AndStaysStopped()
    {
        using var folder = new TempFolder();
        string path = folder.File("deleted.wav", Binary.WavWithSamples(8000));
        var library = new LibraryService(new[]
        {
            new Track { Id = "gone", Path = path, Status = TrackStatus.Ready }
        });
        using var engine = new PlaybackEngine(library, new QueueService());
        var errors = new List<PlaybackErrorEventArgs>();
        engine.Error += (_, e) => errors.Add(e);
        File.Delete(path);

        engine.Restore("gone", TimeSpan.FromSeconds(1));

        Assert.Single(errors);
        Assert.Contains("文件不可播放", errors[0].Message);
        Assert.Equal(PlaybackState.Stopped, engine.Snapshot.State);
    }

    [Fact]
    public async Task PlayAsync_AfterRestore_ReusesDecoderAndSeeksToSavedPosition()
    {
        using var folder = new TempFolder();
        string path = folder.File("resume.wav", Binary.WavWithSamples(LongWavSamples));
        var library = new LibraryService(new[]
        {
            new Track { Id = "t1", Path = path, Status = TrackStatus.Ready }
        });
        using var engine = new PlaybackEngine(library, new QueueService());
        var errors = new List<PlaybackErrorEventArgs>();
        engine.Error += (_, e) => errors.Add(e);

        engine.Restore("t1", TimeSpan.FromSeconds(42.5));
        Assert.True(engine.HasPreparedDecoderWithoutOutput);

        await engine.PlayAsync("t1", TimeSpan.FromSeconds(42.5));

        Assert.Equal(1, engine.PreparedDecoderReuseCount);
        Assert.Equal(42.5d, engine.LastReusedStartAt.TotalSeconds, 1);
        Assert.False(engine.HasPreparedDecoderWithoutOutput);
        Assert.Empty(errors);
        Assert.Equal("t1", engine.Snapshot.CurrentTrackId);
    }

    [Fact]
    public async Task PlayAsync_WithDifferentTrack_ReopensDecoder()
    {
        using var folder = new TempFolder();
        string first = folder.File("a.wav", Binary.WavWithSamples(LongWavSamples));
        string second = folder.File("b.wav", Binary.WavWithSamples(LongWavSamples));
        var library = new LibraryService(new[]
        {
            new Track { Id = "a", Path = first, Status = TrackStatus.Ready },
            new Track { Id = "b", Path = second, Status = TrackStatus.Ready }
        });
        using var engine = new PlaybackEngine(library, new QueueService());

        engine.Restore("a", TimeSpan.FromSeconds(5));
        await engine.PlayAsync("b", TimeSpan.Zero);

        Assert.Equal(0, engine.PreparedDecoderReuseCount);
        Assert.False(engine.HasPreparedDecoderWithoutOutput);
        Assert.Equal("b", engine.Snapshot.CurrentTrackId);
    }
}

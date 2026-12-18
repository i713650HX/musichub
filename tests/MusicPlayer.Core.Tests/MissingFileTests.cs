namespace MusicPlayer.Core.Tests;

public sealed class MissingFileTests
{
    [Fact]
    public async Task DeletedFile_IsRefreshedToMissing_ThenRemoved()
    {
        using var folder = new TempFolder();
        string path = folder.File("Gone.wav", Binary.EmptyWav());
        var library = new LibraryService();
        var events = new List<LibraryChangedEventArgs>();
        library.Changed += (_, e) => events.Add(e);

        ImportResult import = await library.ImportPathsAsync(
            new[] { path },
            new Progress<ImportProgress>(),
            CancellationToken.None);
        Assert.Equal(1, import.Added);
        Assert.Equal(TrackStatus.Ready, library.Tracks[0].Status);

        File.Delete(path);

        int refreshed = library.RefreshMissing();

        Assert.Equal(1, refreshed);
        Assert.Equal(TrackStatus.Missing, library.Tracks[0].Status);
        Assert.Equal("文件不存在或已被移动，可从列表移除。", library.Tracks[0].StatusMessage);

        int removed = library.RemoveMissing();

        Assert.Equal(1, removed);
        Assert.Empty(library.Tracks);
        Assert.Equal(ChangeKind.Updated, events[^2].Kind);
        Assert.Equal(ChangeKind.Removed, events[^1].Kind);
    }

    [Fact]
    public void ExistingUnreadableAndUnsupportedTracks_AreNotRemoved()
    {
        using var folder = new TempFolder();
        string existing = folder.File("StillThere.wav", Binary.EmptyWav());
        var library = new LibraryService(new[]
        {
            new Track { Id = "unreadable", Path = existing, Status = TrackStatus.Unreadable },
            new Track { Id = "unsupported", Path = existing, Status = TrackStatus.Unsupported },
            new Track { Id = "empty-path", Path = string.Empty, Status = TrackStatus.Missing }
        });

        int removed = library.RemoveMissing();

        Assert.Equal(0, removed);
        Assert.Equal(3, library.Tracks.Count);
        Assert.Contains(library.Tracks, track => track.Id == "unreadable");
        Assert.Contains(library.Tracks, track => track.Id == "unsupported");
        Assert.Contains(library.Tracks, track => track.Id == "empty-path");
    }

    [Fact]
    public void RefreshMissing_IsIdempotent_AndDoesNotRaiseChangedTwice()
    {
        using var folder = new TempFolder();
        string path = folder.File("Deleted.wav", Binary.EmptyWav());
        var library = new LibraryService(new[]
        {
            new Track { Id = "deleted", Path = path, Status = TrackStatus.Ready }
        });
        int changedCount = 0;
        library.Changed += (_, _) => changedCount++;

        File.Delete(path);

        Assert.Equal(1, library.RefreshMissing());
        Assert.Equal(1, changedCount);

        Assert.Equal(0, library.RefreshMissing());
        Assert.Equal(1, changedCount);
    }

    [Fact]
    public void UnreadyRemovableDrive_IsSkippedByRefreshAndRemove()
    {
        const string root = @"Z:\";
        if (new DriveInfo(root).IsReady)
        {
            // The guard is a no-op when the drive is actually mounted.
            return;
        }

        var library = new LibraryService(new[]
        {
            new Track { Id = "usb", Path = Path.Combine(root, "song.mp3"), Status = TrackStatus.Ready }
        });
        int changedCount = 0;
        library.Changed += (_, _) => changedCount++;

        Assert.Equal(0, library.RefreshMissing());
        Assert.Equal(0, library.RemoveMissing());
        Assert.Equal(0, changedCount);
        Assert.Single(library.Tracks);
        Assert.Equal(TrackStatus.Ready, library.Tracks[0].Status);
        Assert.Null(library.Tracks[0].StatusMessage);
    }

    [Fact]
    public void RefreshMissing_LeavesExistingFilesUntouched()
    {
        using var folder = new TempFolder();
        string existing = folder.File("Alive.wav", Binary.EmptyWav());
        var library = new LibraryService(new[]
        {
            new Track { Id = "alive", Path = existing, Status = TrackStatus.Ready }
        });
        int changedCount = 0;
        library.Changed += (_, _) => changedCount++;

        Assert.Equal(0, library.RefreshMissing());
        Assert.Equal(0, changedCount);
        Assert.Equal(TrackStatus.Ready, library.Tracks[0].Status);
    }
}

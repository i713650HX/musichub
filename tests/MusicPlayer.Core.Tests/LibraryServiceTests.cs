namespace MusicPlayer.Core.Tests;

public sealed class LibraryServiceTests
{
    [Fact]
    public async Task EmptyFolderImport_ReturnsChineseMessage_AndDoesNotRaiseChanged()
    {
        using var folder = new TempFolder();
        var library = new LibraryService();
        int changedCount = 0;
        library.Changed += (_, _) => changedCount++;

        ImportResult result = await library.ImportPathsAsync(
            new[] { folder.Root },
            new Progress<ImportProgress>(),
            CancellationToken.None);

        Assert.Equal(0, result.Added);
        Assert.Contains("该文件夹内没有可播放的音频文件。", result.Messages);
        Assert.Empty(library.Tracks);
        Assert.Equal(0, changedCount);
    }

    [Fact]
    public async Task ImportThenReimport_UpdatesMetadata_AndKeepsFavorite()
    {
        using var folder = new TempFolder();
        string path = folder.File("Song.wav", Binary.EmptyWav());
        var library = new LibraryService();
        var progressValues = new List<ImportProgress>();
        var progress = new Progress<ImportProgress>(p => progressValues.Add(p));

        ImportResult first = await library.ImportPathsAsync(new[] { path }, progress, CancellationToken.None);
        Assert.Equal(1, first.Added);
        Assert.Single(library.Tracks);

        library.SetFavorite(library.Tracks[0].Id, true);
        int changedCount = 0;
        library.Changed += (_, e) =>
        {
            Assert.Equal(ChangeKind.Replaced, e.Kind);
            changedCount++;
        };

        ImportResult second = await library.ImportPathsAsync(new[] { path }, progress, CancellationToken.None);

        Assert.Equal(0, second.Added);
        Assert.Equal(1, second.Skipped);
        Assert.Single(library.Tracks);
        Assert.True(library.Tracks[0].IsFavorite);
        Assert.Equal(1, changedCount);
        Assert.Contains("已更新", second.Messages[0]);
        Assert.NotEmpty(progressValues);
        Assert.Equal(1, progressValues.Last().Total);
    }

    [Fact]
    public async Task ImportUnsupportedFile_IsMarkedUnsupported()
    {
        using var folder = new TempFolder();
        string path = folder.File("bad.mp3", new byte[] { 0x00, 0x01, 0x02 });
        var library = new LibraryService();

        ImportResult result = await library.ImportPathsAsync(new[] { path }, new Progress<ImportProgress>(), CancellationToken.None);

        Assert.Equal(1, result.Added);
        Assert.Equal(TrackStatus.Unsupported, library.Tracks[0].Status);
        Assert.False(string.IsNullOrWhiteSpace(library.Tracks[0].StatusMessage));
    }

    [Fact]
    public void RemoveMissing_RemovesOnlyMissingTracks()
    {
        string deletedPath = Path.Combine(
            Path.GetTempPath(),
            "mptest-missing-" + Guid.NewGuid().ToString("N") + ".mp3");
        var library = new LibraryService(new[]
        {
            new Track { Id = "1", Status = TrackStatus.Ready },
            new Track { Id = "2", Status = TrackStatus.Missing, Path = deletedPath },
            new Track { Id = "3", Status = TrackStatus.Unreadable }
        });

        int removed = library.RemoveMissing();

        Assert.Equal(1, removed);
        Assert.Equal(2, library.Tracks.Count);
        Assert.DoesNotContain(library.Tracks, t => t.Id == "2");
    }

    [Fact]
    public void SetFavorite_RaisesUpdatedEvent()
    {
        var library = new LibraryService(new[] { new Track { Id = "1" } });
        LibraryChangedEventArgs? seen = null;
        library.Changed += (_, e) => seen = e;

        library.SetFavorite("1", true);

        Assert.NotNull(seen);
        Assert.Equal(ChangeKind.Updated, seen!.Kind);
        Assert.True(library.Tracks[0].IsFavorite);
    }

    [Fact]
    public void Search_MatchesTitleArtistAlbumAndFileName()
    {
        var library = new LibraryService(new[]
        {
            new Track { Id = "1", Title = "夜曲", Artist = "周杰伦", Album = "十一月的萧邦", FileName = "Nocturne.mp3" },
            new Track { Id = "2", Title = "晴天", Artist = "Jay Chou", Album = "叶惠美", FileName = "Sunny.mp3" },
            new Track { Id = "3", Title = "稻香", Artist = "Other", Album = "Other", FileName = "Rice.mp3" }
        });

        Assert.Single(library.Search("周杰伦", false));
        Assert.Single(library.Search("叶惠美", false));
        Assert.Single(library.Search("nocturne", false));
        Assert.Single(library.Search("晴天", false));
        Assert.Empty(library.Search("not-present", false));
        Assert.Equal(3, library.Search(string.Empty, false).Count);
    }

    [Fact]
    public void Search_FavoritesOnly_FiltersCorrectly()
    {
        var library = new LibraryService(new[]
        {
            new Track { Id = "1", Title = "Fav song", Artist = "A", Album = "X", IsFavorite = true },
            new Track { Id = "2", Title = "Plain song", Artist = "A", Album = "X", IsFavorite = false }
        });

        IReadOnlyList<Track> favOnly = library.Search("song", true);
        IReadOnlyList<Track> all = library.Search("song", false);

        Assert.Single(favOnly);
        Assert.Equal("Fav song", favOnly[0].Title);
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void SearchService_UsesOrdinalIgnoreCaseForChineseKeywords()
    {
        var tracks = new[]
        {
            new Track { Title = "夜曲", Artist = "周杰伦", Album = "专辑", FileName = "a.mp3" }
        };

        Assert.Single(SearchService.Query(tracks, "夜曲", false));
        Assert.Empty(SearchService.Query(tracks, "夜", true));
    }
}

using System.Text;
using System.Text.Json;

namespace MusicPlayer.Core.Tests;

public sealed class StateStoreTests
{
    [Fact]
    public void SaveThenLoad_RoundTripsAllFields_WithCamelCaseJson()
    {
        using var folder = new TempFolder();
        var store = new StateStore(folder.StatePath());
        var state = new AppState
        {
            SchemaVersion = 1,
            Volume = 0.37d,
            Muted = true,
            PlayMode = PlayMode.Shuffle,
            FavoritesOnlyFilter = true,
            PositionSeconds = 12.5d,
            CurrentTrackId = "track-1",
            Queue = new List<string> { "track-1", "track-2" },
            Library = new List<Track>
            {
                new Track
                {
                    Id = "track-1",
                    Path = @"C:\Music\A.mp3",
                    Title = "夜曲",
                    Artist = "周杰伦",
                    Album = "十一月的萧邦",
                    IsFavorite = true,
                    Duration = TimeSpan.FromSeconds(215),
                    SizeBytes = 123456L,
                    Status = TrackStatus.Ready
                }
            }
        };

        store.Save(state);
        string json = File.ReadAllText(store.StateFilePath, Encoding.UTF8);
        AppState loaded = store.Load();

        Assert.Contains("\"schemaVersion\"", json);
        Assert.Contains("\"favoritesOnlyFilter\"", json);
        Assert.DoesNotContain("\"SchemaVersion\"", json);
        Assert.Equal(0.37d, loaded.Volume, 3);
        Assert.True(loaded.Muted);
        Assert.Equal(PlayMode.Shuffle, loaded.PlayMode);
        Assert.True(loaded.FavoritesOnlyFilter);
        Assert.Equal(12.5d, loaded.PositionSeconds, 3);
        Assert.Equal("track-1", loaded.CurrentTrackId);
        Assert.Equal(2, loaded.Queue.Count);
        Assert.Single(loaded.Library);
        Assert.Equal("夜曲", loaded.Library[0].Title);
        Assert.Equal("周杰伦", loaded.Library[0].Artist);
        Assert.Equal(TimeSpan.FromSeconds(215), loaded.Library[0].Duration);
        Assert.True(loaded.Library[0].IsFavorite);
        Assert.Equal(123456L, loaded.Library[0].SizeBytes);
        Assert.Equal(2, loaded.SchemaVersion);
        Assert.Null(store.LastLoadMessage);
    }

    [Fact]
    public void StateFile_HasNoUtf8Bom()
    {
        using var folder = new TempFolder();
        var store = new StateStore(folder.StatePath());

        store.Save(new AppState());

        byte[] bytes = File.ReadAllBytes(store.StateFilePath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
    }

    [Fact]
    public void CorruptState_IsQuarantined_AndEmptyStateReturned()
    {
        using var folder = new TempFolder();
        var store = new StateStore(folder.StatePath());
        File.WriteAllText(store.StateFilePath, "{ this is not json", Encoding.UTF8);

        AppState loaded = store.Load();

        Assert.Empty(loaded.Library);
        Assert.Equal(2, loaded.SchemaVersion);
        Assert.False(string.IsNullOrWhiteSpace(store.LastLoadMessage));
        Assert.Contains("损坏", store.LastLoadMessage);
        Assert.DoesNotContain("this is not json", File.Exists(store.StateFilePath) ? File.ReadAllText(store.StateFilePath) : string.Empty);
        Assert.NotEmpty(Directory.GetFiles(folder.Root, "state.corrupt-*.json"));
    }

    [Fact]
    public void CorruptPrimaryState_FallsBackToBackup()
    {
        using var folder = new TempFolder();
        var store = new StateStore(folder.StatePath());
        store.Save(new AppState { Volume = 0.11d, CurrentTrackId = "backup-track" });
        store.Save(new AppState { Volume = 0.99d, CurrentTrackId = "new-track" });
        File.WriteAllText(store.StateFilePath, "not json at all", Encoding.UTF8);

        AppState loaded = store.Load();

        Assert.Equal("backup-track", loaded.CurrentTrackId);
        Assert.Equal(0.11d, loaded.Volume, 3);
        Assert.Null(store.LastLoadMessage);
    }

    [Fact]
    public void FutureSchemaVersion_IsRejectedWithChineseHint()
    {
        using var folder = new TempFolder();
        var store = new StateStore(folder.StatePath());
        string json = JsonSerializer.Serialize(new AppState { SchemaVersion = 99 });
        File.WriteAllText(store.StateFilePath, json, Encoding.UTF8);

        AppState loaded = store.Load();

        Assert.Empty(loaded.Library);
        Assert.Equal(2, loaded.SchemaVersion);
        Assert.Contains("版本过新", store.LastLoadMessage);
        Assert.True(File.Exists(Path.Combine(folder.Root, "state.bak.json")));
    }

    [Fact]
    public void DefaultStateFilePath_UsesYoMusicPlayerFolder()
    {
        var store = new StateStore();

        Assert.EndsWith(Path.Combine("YoMusicPlayer", "state.json"), store.StateFilePath);
    }
}

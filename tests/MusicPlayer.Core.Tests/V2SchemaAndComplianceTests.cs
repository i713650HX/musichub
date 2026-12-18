using System.Text;

namespace MusicPlayer.Core.Tests;

public sealed class V2SchemaAndComplianceTests
{
    [Fact]
    public void V1State_MigratesToV2_AndKeepsOneTimeBackup()
    {
        using var folder = new TempFolder();
        string path = folder.StatePath();
        string v1Json = "{\"schemaVersion\":1,\"library\":[{\"id\":\"t1\",\"path\":\"C:\\\\music\\\\a.mp3\",\"title\":\"A\"}],\"queue\":[\"t1\"]}";
        File.WriteAllText(path, v1Json, Encoding.UTF8);
        var store = new StateStore(path);

        AppState loaded = store.Load();

        Assert.Equal(2, loaded.SchemaVersion);
        Assert.Single(loaded.Library);
        Assert.Equal("LocalFile", loaded.Library[0].Origin);
        Assert.Equal("Library", loaded.SelectedTab);
        Assert.NotNull(loaded.Plugins);
        Assert.True(File.Exists(Path.Combine(folder.Root, "state.v1.bak.json")));
        Assert.Contains("\"schemaVersion\":1", File.ReadAllText(Path.Combine(folder.Root, "state.v1.bak.json")));

        File.WriteAllText(path, "{\"schemaVersion\":1,\"library\":[]}", Encoding.UTF8);
        store.Load();
        Assert.Contains("\"t1\"", File.ReadAllText(Path.Combine(folder.Root, "state.v1.bak.json")));
    }

    [Fact]
    public void EphemeralTracks_AreNotPersisted_AndRemovedFromQueue()
    {
        using var folder = new TempFolder();
        var store = new StateStore(folder.StatePath());
        var state = new AppState
        {
            Library = new List<Track>
            {
                new Track { Id = "normal", Path = "C:\\a.mp3", Title = "Normal" },
                new Track { Id = "temp", Path = "C:\\b.mp3", Title = "Temp", IsEphemeral = true, Origin = "UrlStream" }
            },
            Queue = new List<string> { "normal", "temp" },
            CurrentTrackId = "temp"
        };

        store.Save(state);
        AppState loaded = store.Load();

        Assert.Single(loaded.Library);
        Assert.Equal("normal", loaded.Library[0].Id);
        Assert.Equal(new[] { "normal" }, loaded.Queue);
        Assert.Null(loaded.CurrentTrackId);
    }

    [Fact]
    public void Compliance_GatesEachFeature_WithChineseHint()
    {
        using var folder = new TempFolder();
        var config = new ConfigStore(Path.Combine(folder.Root, "config.json"));
        var compliance = new ComplianceService(config);

        Assert.False(compliance.IsAcknowledged(ComplianceFeature.Online));
        Assert.False(compliance.IsAllowed(ComplianceFeature.Online, out string message));
        Assert.Contains("确认合规声明", message);

        compliance.Acknowledge(ComplianceFeature.Online);
        Assert.True(compliance.IsAcknowledged(ComplianceFeature.Online));
        Assert.True(compliance.IsAllowed(ComplianceFeature.Online, out message));
        Assert.Equal(string.Empty, message);
        Assert.False(compliance.IsAcknowledged(ComplianceFeature.Download));
    }

    [Fact]
    public void ConfigAndHistory_StoreSeparately_AndCapHistoryAt200()
    {
        using var folder = new TempFolder();
        var config = new ConfigStore(Path.Combine(folder.Root, "config.json"));
        var history = new HistoryStore(Path.Combine(folder.Root, "history.json"));

        config.Save(new AppConfig { DownloadDirectory = "D:\\songs", SpeedLimitBytesPerSec = 4096 });
        var h = history.Load();
        for (int i = 0; i < 205; i++)
        {
            h.DownloadHistory.Add(new DownloadJob { Id = i.ToString() });
        }

        history.Save(h);

        Assert.Equal("D:\\songs", config.Load().DownloadDirectory);
        Assert.Equal(4096, config.Load().SpeedLimitBytesPerSec);
        Assert.Equal(200, history.Load().DownloadHistory.Count);
        Assert.False(File.Exists(Path.Combine(folder.Root, "state.json")));
    }
}

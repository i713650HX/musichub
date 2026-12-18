using System.Text;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core.Tests;

public sealed class V2PluginAndTranscodeTests
{
    [Fact]
    public void IlScanner_RejectsAssemblyUsingNetwork_AndAcceptsCleanAbstractions()
    {
        Assert.False(PluginIlScanner.TryValidate(typeof(NetworkGateway).Assembly.Location, out string reason));
        Assert.Contains("forbidden", reason);

        Assert.True(
            PluginIlScanner.TryValidate(typeof(ISourcePlugin).Assembly.Location, out reason),
            reason);
    }

    [Fact]
    public void IlScanner_RejectsMissingFile()
    {
        Assert.False(PluginIlScanner.TryValidate(@"C:\no\such\plugin.dll", out string reason));
        Assert.Contains("not found", reason);
    }

    [Fact]
    public void ThreeConsecutiveFailures_DisablePlugin()
    {
        using var folder = new TempFolder();
        var config = new ConfigStore(Path.Combine(folder.Root, "config.json"));
        var compliance = new ComplianceService(config);
        compliance.Acknowledge(ComplianceFeature.Plugin);
        var manager = new PluginManager(compliance, config, new[]
        {
            new PluginDescriptor { Id = "p1", State = PluginState.Enabled }
        });
        var events = new List<PluginStateChangedEventArgs>();
        manager.StateChanged += (_, e) => events.Add(e);

        manager.RecordFailure("p1", "crash");
        manager.RecordFailure("p1", "crash");
        Assert.Equal(PluginState.Enabled, manager.Plugins[0].State);

        manager.RecordFailure("p1", "crash");
        Assert.Equal(PluginState.Disabled, manager.Plugins[0].State);
        Assert.Contains("crash", manager.Plugins[0].DisabledReason);
        Assert.Contains(events, e => e.State == PluginState.Disabled);
    }

    [Fact]
    public async Task PluginInstall_RequiresCompliance()
    {
        using var folder = new TempFolder();
        var config = new ConfigStore(Path.Combine(folder.Root, "config.json"));
        var compliance = new ComplianceService(config);
        var manager = new PluginManager(compliance, config);

        PluginInstallResult result = await manager.InstallAsync(
            typeof(NetworkGateway).Assembly.Location, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("确认合规声明", result.Message);
    }

    [Fact]
    public void NamingTemplate_RendersVariables_AndSanitizesFileName()
    {
        string rendered = NamingTemplate.Render(
            "{index} - {artist} - {title} ({date})",
            "a/b:c", "artist", "album", 7,
            new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero));

        Assert.DoesNotContain("/", rendered);
        Assert.DoesNotContain(":", rendered);
        Assert.Contains("7", rendered);
        Assert.Contains("20261214", rendered);
        Assert.Contains("a_b_c", rendered);
    }

    [Fact]
    public void FfmpegRuntime_MissingResource_ReportsChineseAndDisables()
    {
        using var folder = new TempFolder();
        var runtime = new FfmpegRuntime(_ => null, folder.Root);

        Assert.False(runtime.EnsureExtractedAndVerified(out string? message));
        Assert.NotNull(message);
        Assert.Contains("转码组件", message);
        Assert.False(runtime.IsAvailable);
    }

    [Fact]
    public void FfmpegRuntime_BuildArgument_ContainsNoShellAndRequiredFlags()
    {
        using var folder = new TempFolder();
        byte[] binary = Encoding.ASCII.GetBytes("fake-ffmpeg");
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(binary));
        var resources = new Dictionary<string, byte[]>
        {
            [FfmpegRuntime.FfmpegResourceName] = binary,
            [FfmpegRuntime.HashResourceName] = Encoding.UTF8.GetBytes(hash)
        };
        var runtime = new FfmpegRuntime(name => resources.TryGetValue(name, out byte[]? v) ? v : null, folder.Root);

        Assert.True(runtime.EnsureExtractedAndVerified(out string? message), message);
        Assert.True(runtime.IsAvailable);

        var job = new TranscodeJob { OutputFormat = "flac" };
        string argument = runtime.BuildArgument(job, "C:\\in.wav", "C:\\out.flac");

        Assert.Contains("-nostdin", argument);
        Assert.Contains("-progress", argument);
        Assert.Contains("-c:a flac", argument);
        Assert.Contains("C:\\in.wav", argument);
        Assert.DoesNotContain("&", argument);
        Assert.DoesNotContain("|", argument);
    }
}

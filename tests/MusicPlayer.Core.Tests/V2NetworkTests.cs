using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace MusicPlayer.Core.Tests;

internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
    public readonly List<HttpRequestMessage> Seen = new List<HttpRequestMessage>();

    public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        _responder = responder;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Seen.Add(request);
        return Task.FromResult(_responder(request));
    }
}

internal static class Http
{
    public static HttpResponseMessage Response(
        HttpStatusCode code,
        string content = "",
        string? etag = null)
    {
        var response = new HttpResponseMessage(code)
        {
            Content = new StringContent(content, Encoding.UTF8)
        };
        if (etag != null)
        {
            response.Headers.ETag = new EntityTagHeaderValue(etag);
        }

        return response;
    }
}

public sealed class V2NetworkTests
{
    private static NetworkPolicy Policy(params string[] hosts)
    {
        return new NetworkPolicy { AllowedHosts = hosts };
    }

    [Fact]
    public void ValidateUrl_RejectsNonHttpNonWhitelistedAndCommercialHosts()
    {
        Assert.Equal("INVALID_URL", Assert.Throws<NetworkGatewayException>(
            () => NetworkGateway.ValidateUrl("ftp://nas/song.mp3", Policy("nas"))).Code);
        Assert.Equal("HOST_NOT_ALLOWED", Assert.Throws<NetworkGatewayException>(
            () => NetworkGateway.ValidateUrl("https://nas/song.mp3", Policy())).Code);
        Assert.Equal("HOST_REJECTED", Assert.Throws<NetworkGatewayException>(
            () => NetworkGateway.ValidateUrl("https://www.youtube.com/watch?v=x", Policy("www.youtube.com"))).Code);
        NetworkGateway.ValidateUrl("http://nas.local/song.mp3", Policy("nas.local"));
    }

    [Fact]
    public async Task ProbeAsync_404And403_ReturnChineseMessages()
    {
        using var notFound = new NetworkGateway(new StubHandler(_ => Http.Response(HttpStatusCode.NotFound)));
        var ex404 = await Assert.ThrowsAsync<NetworkGatewayException>(
            () => notFound.ProbeAsync("https://nas/a.mp3", Policy("nas"), CancellationToken.None));
        Assert.Contains("404", ex404.Message);

        using var forbidden = new NetworkGateway(new StubHandler(_ => Http.Response(HttpStatusCode.Forbidden)));
        var ex403 = await Assert.ThrowsAsync<NetworkGatewayException>(
            () => forbidden.ProbeAsync("https://nas/a.mp3", Policy("nas"), CancellationToken.None));
        Assert.Contains("拒绝", ex403.Message);
    }

    [Fact]
    public async Task Download_206_AppendsToExistingPart()
    {
        using var folder = new TempFolder();
        string temp = folder.File("song.mp3.part", Encoding.ASCII.GetBytes("HEAD"));
        var handler = new StubHandler(request =>
        {
            Assert.NotNull(request.Headers.Range);
            Assert.Equal(4, request.Headers.Range!.Ranges.First().From);
            return Http.Response(HttpStatusCode.PartialContent, "TAIL", "\"v1\"");
        });
        using var gateway = new NetworkGateway(handler);

        await gateway.DownloadToFileAsync("https://nas/a.mp3", temp, new NetworkPolicy
        {
            AllowedHosts = new[] { "nas" },
            StartOffset = 4,
            ETag = "\"v1\""
        }, null!, CancellationToken.None);

        Assert.Equal("HEADTAIL", Encoding.ASCII.GetString(File.ReadAllBytes(temp)));
    }

    [Fact]
    public async Task Download_200_TruncatesAndRestarts()
    {
        using var folder = new TempFolder();
        string temp = folder.File("song.mp3.part", Encoding.ASCII.GetBytes("OLD"));
        var handler = new StubHandler(_ => Http.Response(HttpStatusCode.OK, "FRESH"));
        using var gateway = new NetworkGateway(handler);

        await gateway.DownloadToFileAsync("https://nas/a.mp3", temp, Policy("nas"), null!, CancellationToken.None);

        Assert.Equal("FRESH", Encoding.ASCII.GetString(File.ReadAllBytes(temp)));
    }

    [Fact]
    public async Task Download_416_RestartsFromBeginning()
    {
        using var folder = new TempFolder();
        string temp = folder.File("song.mp3.part", Encoding.ASCII.GetBytes("STALE"));
        int call = 0;
        var handler = new StubHandler(request =>
        {
            call++;
            return call == 1
                ? Http.Response(HttpStatusCode.RequestedRangeNotSatisfiable)
                : Http.Response(HttpStatusCode.OK, "COMPLETE");
        });
        using var gateway = new NetworkGateway(handler);

        await gateway.DownloadToFileAsync("https://nas/a.mp3", temp, new NetworkPolicy
        {
            AllowedHosts = new[] { "nas" },
            StartOffset = 100
        }, null!, CancellationToken.None);

        Assert.Equal(2, call);
        Assert.Equal("COMPLETE", Encoding.ASCII.GetString(File.ReadAllBytes(temp)));
    }

    [Fact]
    public async Task Download_403_ThrowsWithoutRetry()
    {
        int calls = 0;
        var handler = new StubHandler(_ =>
        {
            calls++;
            return Http.Response(HttpStatusCode.Forbidden);
        });
        using var gateway = new NetworkGateway(handler, new[] { TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero });

        using var folder = new TempFolder();
        var ex = await Assert.ThrowsAsync<NetworkGatewayException>(() => gateway.DownloadToFileAsync(
            "https://nas/a.mp3", Path.Combine(folder.Root, "x.part"),
            Policy("nas"), null!, CancellationToken.None));

        Assert.Equal("HTTP_ERROR", ex.Code);
        Assert.Equal(403, ex.StatusCode);
        Assert.Equal(1, calls);
    }
}

using System.Net;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core.Tests;

/// <summary>
/// Regression tests for the production code path: the default-constructed NetworkGateway
/// uses a real HttpClientHandler. StubHandler-based tests cannot catch auto-redirect
/// behaviour, so these proofs bypass stubs and use a real local HTTP listener.
/// </summary>
public sealed class RedirectSecurityTests
{
    private sealed class RedirectServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        public int Port { get; }
        public string Prefix => $"http://127.0.0.1:{Port}/";

        public RedirectServer(Func<HttpListenerRequest, (int status, string? location, string body)> responder)
        {
            Port = GetFreePort();
            _listener.Prefixes.Add(Prefix);
            _listener.Start();
            _loop = Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    HttpListenerContext ctx;
                    try { ctx = await _listener.GetContextAsync().ConfigureAwait(false); }
                    catch { break; }
                    try
                    {
                        var (status, location, body) = responder(ctx.Request);
                        ctx.Response.StatusCode = status;
                        if (location != null) ctx.Response.RedirectLocation = location;
                        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(body);
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                    }
                    catch { /* listener shutting down */ }
                    finally { try { ctx.Response.Close(); } catch { /* ignore */ } }
                }
            });
        }

        private static int GetFreePort()
        {
            var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
            _listener.Close();
            try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch { /* ignore */ }
        }
    }

    [Fact]
    public async Task DefaultGateway_BlocksRedirectToRejectedHost()
    {
        // Real production constructor + real HttpClientHandler + real HTTP 302.
        using var server = new RedirectServer(_ =>
            (302, "https://www.youtube.com/watch?v=abc", string.Empty));
        using var gateway = new NetworkGateway();

        var ex = await Assert.ThrowsAsync<NetworkGatewayException>(() => gateway.FetchAsync(
            new FetchRequest { Url = server.Prefix + "start" },
            new[] { "127.0.0.1" },
            CancellationToken.None));

        Assert.Equal("HOST_REJECTED", ex.Code);
    }

    [Fact]
    public async Task DefaultGateway_ReturnsFinalUrlAfterAllowedRedirect()
    {
        // 302 stays on the allowed host and lands on a 200; FinalUrl must be the real end point.
        RedirectServer? server = null;
        server = new RedirectServer(req =>
            req.Url!.AbsolutePath == "/start"
                ? (302, server!.Prefix + "final", string.Empty)
                : (200, null, "done"));
        using (server)
        using (var gateway = new NetworkGateway())
        {
            FetchResult result = await gateway.FetchAsync(
                new FetchRequest { Url = server.Prefix + "start" },
                new[] { "127.0.0.1" },
                CancellationToken.None);

            Assert.Equal(200, result.StatusCode);
            Assert.Equal("done", result.Text);
            Assert.Equal(server.Prefix + "final", result.FinalUrl);
        }
    }
}

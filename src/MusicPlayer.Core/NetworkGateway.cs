using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

/// <summary>
/// The only HTTP egress in Core. Direct http(s) links only; no platform scraping or DRM handling.
/// </summary>
public sealed class NetworkGateway : INetworkGateway, IDisposable
{
    private static readonly string[] RejectedHosts =
    {
        "youtube.com", "youtu.be", "spotify.com", "music.apple.com",
        "bilibili.com", "music.163.com", "y.qq.com", "kugou.com", "kuwo.cn"
    };

    // _client follows redirects for the v2 Probe/Download paths (short links are common).
    // _fetchClient never auto-follows: FetchAsync validates every redirect hop itself so a
    // plugin cannot hop from an allowed host to a rejected one unnoticed.
    private readonly HttpClient _client;
    private readonly HttpClient _fetchClient;
    private readonly HttpMessageHandler? _ownedHandler;
    private readonly TimeSpan[] _retryDelays;

    private static readonly TimeSpan[] DefaultRetryDelays =
    {
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(16)
    };

    public NetworkGateway()
    {
        // Two independent handlers: downloads follow redirects, declarative fetch does not.
        _ownedHandler = null;
        _client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _fetchClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _retryDelays = DefaultRetryDelays;
    }

    public NetworkGateway(HttpMessageHandler handler, TimeSpan[]? retryDelays = null)
    {
        // Injected handler (tests) never auto-follows, so both paths can inspect 3xx
        // themselves. Share it and dispose it exactly once below.
        _ownedHandler = handler;
        _client = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _fetchClient = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _retryDelays = retryDelays ?? DefaultRetryDelays;
    }

    public static bool IsRejectedHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        string lower = host.Trim().ToLowerInvariant();
        return RejectedHosts.Any(rejected =>
            lower == rejected || lower.EndsWith("." + rejected, StringComparison.Ordinal));
    }

    public static void ValidateUrl(string url, NetworkPolicy policy)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new NetworkGatewayException("INVALID_URL", "链接不能为空。");
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new NetworkGatewayException("INVALID_URL", "仅支持 http 或 https 直链。");
        }

        string host = uri.Host.ToLowerInvariant();
        foreach (string rejected in RejectedHosts)
        {
            if (host == rejected || host.EndsWith("." + rejected, StringComparison.Ordinal))
            {
                throw new NetworkGatewayException("HOST_REJECTED", "不支持该站点的抓取或下载。");
            }
        }

        string[] allowed = policy?.AllowedHosts ?? Array.Empty<string>();
        if (allowed.Length == 0)
        {
            throw new NetworkGatewayException("HOST_NOT_ALLOWED", "请先在设置中配置允许访问的主机。");
        }

        if (!allowed.Any(h => string.Equals(h.Trim(), host, StringComparison.OrdinalIgnoreCase)))
        {
            throw new NetworkGatewayException("HOST_NOT_ALLOWED", "该主机不在允许列表中。");
        }
    }

    public async Task<HttpResourceInfo> ProbeAsync(string url, NetworkPolicy policy, CancellationToken ct)
    {
        ValidateUrl(url, policy);
        using var request = new HttpRequestMessage(HttpMethod.Head, url);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(policy.ConnectTimeoutSeconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);

        using HttpResponseMessage response = await _client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token)
            .ConfigureAwait(false);

        if ((int)response.StatusCode >= 400)
        {
            throw new NetworkGatewayException(
                "HTTP_ERROR",
                response.StatusCode == HttpStatusCode.NotFound ? "资源不存在（404）。" : "服务器拒绝了访问。",
                (int)response.StatusCode);
        }

        return BuildInfo(response);
    }

    public async Task DownloadToFileAsync(
        string url,
        string tempPath,
        NetworkPolicy policy,
        IProgress<DownloadProgress> progress,
        CancellationToken ct)
    {
        ValidateUrl(url, policy);
        if (string.IsNullOrWhiteSpace(tempPath))
        {
            throw new NetworkGatewayException("INVALID_PATH", "临时文件路径无效。");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(tempPath)) ?? AppContext.BaseDirectory);
        long resumeFrom = policy.StartOffset > 0 && File.Exists(tempPath) ? policy.StartOffset : 0;
        if (resumeFrom > 0 && new FileInfo(tempPath).Length != resumeFrom)
        {
            resumeFrom = 0;
        }

        int attempt = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (resumeFrom > 0)
                {
                    request.Headers.Range = new RangeHeaderValue(resumeFrom, null);
                    if (!string.IsNullOrWhiteSpace(policy.ETag))
                    {
                        request.Headers.IfRange = new RangeConditionHeaderValue(policy.ETag);
                    }
                    else if (!string.IsNullOrWhiteSpace(policy.LastModified)
                        && DateTimeOffset.TryParse(policy.LastModified, out DateTimeOffset parsed))
                    {
                        request.Headers.IfRange = new RangeConditionHeaderValue(parsed.UtcDateTime);
                    }
                }

                using var response = await _client.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

                int status = (int)response.StatusCode;
                if (status == 416)
                {
                    resumeFrom = 0;
                    Truncate(tempPath);
                    progress?.Report(new DownloadProgress
                    {
                        Kind = DownloadProgressKind.Retrying,
                        Message = "服务器不支持从该位置续传，已从头开始。"
                    });
                    continue;
                }

                if (status >= 400)
                {
                    throw new NetworkGatewayException(
                        "HTTP_ERROR",
                        status == 404 ? "资源不存在（404）。" : "服务器拒绝了访问（" + status.ToString() + "）。",
                        status);
                }

                bool append = status == 206 && resumeFrom > 0;
                if (!append)
                {
                    Truncate(tempPath);
                    resumeFrom = 0;
                }

                await WriteBodyAsync(response, tempPath, append, policy, progress!, ct).ConfigureAwait(false);
                return;
            }
            catch (NetworkGatewayException ex) when (ex.Code == "HTTP_ERROR"
                && ex.StatusCode >= 400 && ex.StatusCode != 408 && ex.StatusCode != 429)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (attempt < _retryDelays.Length)
            {
                attempt++;
                progress?.Report(new DownloadProgress
                {
                    Kind = DownloadProgressKind.Retrying,
                    RetryCount = attempt,
                    Message = "网络请求失败，正在重试。"
                });
                await Task.Delay(_retryDelays[attempt - 1], ct).ConfigureAwait(false);
                _ = ex;
            }
        }
    }

    private async Task WriteBodyAsync(
        HttpResponseMessage response,
        string tempPath,
        bool append,
        NetworkPolicy policy,
        IProgress<DownloadProgress> progress,
        CancellationToken ct)
    {
        long received = append ? new FileInfo(tempPath).Length : 0;
        long limit = policy.MaxBytes;
        long? total = response.Content.Headers.ContentLength.HasValue
            ? received + response.Content.Headers.ContentLength.Value
            : null;
        var clock = Stopwatch.StartNew();
        long lastReported = received;
        long lastMs = 0;

        using Stream source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var target = new FileStream(
            tempPath,
            append ? FileMode.Append : FileMode.Create,
            FileAccess.Write,
            FileShare.Read,
            81920,
            useAsync: true);

        var buffer = new byte[81920];
        while (true)
        {
            int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (limit > 0 && received + read > limit)
            {
                throw new NetworkGatewayException("TOO_LARGE", "文件超过允许的大小上限。");
            }

            await ThrottleAsync(policy.SpeedLimitBytesPerSec, received + read, clock, ct).ConfigureAwait(false);
            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            received += read;

            long elapsed = clock.ElapsedMilliseconds;
            if (elapsed - lastMs >= 200 || received - lastReported >= 256 * 1024)
            {
                double speed = elapsed <= 0 ? 0d : received * 1000d / elapsed;
                progress?.Report(new DownloadProgress
                {
                    ReceivedBytes = received,
                    TotalBytes = total ?? 0,
                    SpeedBytesPerSec = speed,
                    Kind = DownloadProgressKind.Downloading
                });
                lastReported = received;
                lastMs = elapsed;
            }
        }

        await target.FlushAsync(ct).ConfigureAwait(false);
        progress?.Report(new DownloadProgress
        {
            ReceivedBytes = received,
            TotalBytes = total ?? received,
            Kind = DownloadProgressKind.Completed
        });
    }

    /// <summary>
    /// v3 declarative fetch. The host validates every redirect hop against the
    /// intersection of user and plug-in host allow lists before issuing a request.
    /// </summary>
    public async Task<FetchResult> FetchAsync(
        FetchRequest request,
        string[] pluginAllowedHosts,
        CancellationToken ct)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Url))
        {
            throw new NetworkGatewayException("INVALID_URL", "请求地址不能为空。");
        }

        string[] allowed = (pluginAllowedHosts ?? Array.Empty<string>())
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Select(h => h.Trim())
            .ToArray();
        if (allowed.Length == 0)
        {
            throw new NetworkGatewayException("HOST_NOT_ALLOWED", "该插件未声明允许访问的主机。");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(
            request.TimeoutSeconds > 0 ? request.TimeoutSeconds : 10));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);

        // Host-managed anonymous session: the plug-in declares the kind, the host performs
        // the device-id handshake and WBI signing. Plug-ins never see cookies or crypto.
        bool biliSession =
            string.Equals(request.SessionKind, BiliWbiSession.SessionKind, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(request.SessionKind, BiliWbiSession.PlayUrlSessionKind, StringComparison.OrdinalIgnoreCase);
        string initialHost = ExtractHost(request.Url);
        if (biliSession &&
            !string.Equals(initialHost, BiliWbiSession.ApiHost, StringComparison.OrdinalIgnoreCase))
        {
            throw new NetworkGatewayException("HOST_NOT_ALLOWED", "该会话仅适用于公开搜索接口。");
        }
        if (biliSession)
        {
            // The plug-in must declare the API host in its allow list; user config still applies.
            if (!allowed.Any(h => string.Equals(h, BiliWbiSession.ApiHost, StringComparison.OrdinalIgnoreCase)))
                throw new NetworkGatewayException("HOST_NOT_ALLOWED", "插件未声明该公开接口主机。");
            request = await BiliWbiSession.ApplyAsync(request, _fetchClient, linked.Token)
                .ConfigureAwait(false);
        }

        string current = request.Url;
        for (int hop = 0; hop <= 5; hop++)
        {
            string host = ExtractHost(current);
            bool controlledBiliApi = biliSession && hop == 0 &&
                string.Equals(host, BiliWbiSession.ApiHost, StringComparison.OrdinalIgnoreCase);
            if (IsRejectedHost(host) && !controlledBiliApi)
            {
                throw new NetworkGatewayException("HOST_REJECTED", "不支持该站点的抓取或下载。");
            }

            if (!allowed.Any(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase)))
            {
                throw new NetworkGatewayException("HOST_NOT_ALLOWED", "目标主机不在允许列表中。");
            }

            using var message = new HttpRequestMessage(
                new HttpMethod(string.IsNullOrEmpty(request.Method) ? "GET" : request.Method),
                current);
            foreach (KeyValuePair<string, string> header in request.Headers ?? new Dictionary<string, string>())
            {
                if (!string.IsNullOrWhiteSpace(header.Key) && header.Value != null)
                {
                    message.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            if (!string.IsNullOrEmpty(request.Body))
            {
                message.Content = new StringContent(request.Body, System.Text.Encoding.UTF8);
            }

            using HttpResponseMessage response = await _fetchClient.SendAsync(
                message, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status >= 300 && status < 400 && response.Headers.Location != null)
            {
                // Never carry a session header across a redirect.
                if (biliSession)
                    throw new NetworkGatewayException("HOST_REJECTED", "会话请求不允许重定向。");
                current = new Uri(new Uri(current), response.Headers.Location).ToString();
                continue;
            }

            if (status >= 400)
            {
                throw new NetworkGatewayException("HTTP_ERROR", "访问失败（" + status.ToString() + "）。", status);
            }

            long max = request.MaxBytes > 0 ? request.MaxBytes : 2L * 1024L * 1024L;
            using Stream stream = await response.Content.ReadAsStreamAsync(linked.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, linked.Token).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > max)
                {
                    throw new NetworkGatewayException("TOO_LARGE", "返回内容超过允许的大小上限。");
                }

                buffer.Write(chunk, 0, read);
            }

            byte[] bytes = buffer.ToArray();
            return new FetchResult
            {
                StatusCode = status,
                ContentType = response.Content.Headers.ContentType?.MediaType ?? "",
                Bytes = bytes,
                Text = System.Text.Encoding.UTF8.GetString(bytes),
                FinalUrl = current
            };
        }

        throw new NetworkGatewayException("TOO_MANY_REDIRECTS", "重定向次数过多。");
    }

    private static string ExtractHost(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host.ToLowerInvariant() : "";
    }

    public void Dispose()
    {
        _client.Dispose();
        _fetchClient.Dispose();
        _ownedHandler?.Dispose();
    }

    private static async Task ThrottleAsync(long limitBytesPerSec, long received, Stopwatch clock, CancellationToken ct)
    {
        if (limitBytesPerSec <= 0)
        {
            return;
        }

        long expectedMs = received * 1000L / limitBytesPerSec;
        long delay = expectedMs - clock.ElapsedMilliseconds;
        if (delay > 0 && delay < 5000)
        {
            await Task.Delay((int)delay, ct).ConfigureAwait(false);
        }
    }

    private static void Truncate(string path)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        stream.Flush(true);
    }

    private static HttpResourceInfo BuildInfo(HttpResponseMessage response)
    {
        return new HttpResourceInfo
        {
            FinalUrl = response.RequestMessage?.RequestUri?.ToString() ?? string.Empty,
            ContentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty,
            ContentLength = response.Content.Headers.ContentLength ?? -1,
            ETag = response.Headers.ETag?.Tag,
            LastModified = response.Content.Headers.LastModified?.ToString("r"),
            StatusCode = (int)response.StatusCode
        };
    }
}

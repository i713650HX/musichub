using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

/// <summary>
/// Host-managed anonymous BiliBili search session. MusicHub acts like a neutral client:
/// it obtains a device id and a public WBI signing key without any user account cookie,
/// then signs the plug-in's query. No login, no VIP/DRM bypass, no user cookie injection.
/// The plug-in never sees cookies or does crypto; it only declares SessionKind="BiliWbi".
/// </summary>
internal static class BiliWbiSession
{
    public const string SessionKind = "BiliWbi";
    public const string PlayUrlSessionKind = "BiliPlayUrl";
    public const string ApiHost = "api.bilibili.com";

    private const string FingertipUrl = "https://api.bilibili.com/x/frontend/finger/spi";
    private const string NavUrl = "https://api.bilibili.com/x/web-interface/nav";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
        "Chrome/120.0.0.0 Safari/537.36";

    // Fixed BiliBili WBI mixin key table (public algorithm).
    private static readonly int[] MixinKeyEncTab =
    {
        46, 47, 18, 2, 53, 8, 23, 32, 15, 50, 10, 31, 58, 3, 45, 35,
        27, 43, 5, 49, 33, 9, 42, 19, 29, 28, 14, 39, 12, 38, 41, 13,
        37, 48, 7, 16, 24, 55, 40, 61, 26, 17, 0, 1, 60, 51, 30, 4,
        22, 25, 54, 21, 56, 59, 6, 63, 57, 62, 11, 36, 20, 34, 44, 52
    };

    private sealed class SessionState
    {
        public string Cookie = "";
        public string MixinKey = "";
    }

    // Cache the anonymous session briefly so a search page + playinfo do not re-handshake.
    private static readonly object CacheGate = new object();
    private static SessionState? _cached;
    private static DateTimeOffset _cachedAt;

    /// <summary>
    /// Prepares the anonymous session and applies the WBI signature to url, returning
    /// the rewritten request (new Url + Cookie/Referer/UA headers). Throws on failure.
    /// </summary>
    public static async Task<FetchRequest> ApplyAsync(
        FetchRequest request, HttpClient client, CancellationToken ct)
    {
        bool playUrl = string.Equals(request.SessionKind, PlayUrlSessionKind,
            StringComparison.OrdinalIgnoreCase);
        SessionState state = await GetSessionAsync(client, ct).ConfigureAwait(false);

        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? uri))
            throw new NetworkGatewayException("INVALID_URL", "签名请求地址无效。");

        var query = HttpUtility.ParseQueryString(uri.Query);
        var clean = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string? key in query.AllKeys)
        {
            if (string.IsNullOrEmpty(key)) continue;
            clean[key] = StripForbidden(query[key] ?? "");
        }

        // Play URL needs a cid; resolve it from the public view API using the bvid.
        if (playUrl)
        {
            string bvid = clean.TryGetValue("bvid", out string? b) ? b : "";
            if (string.IsNullOrEmpty(bvid))
                throw new NetworkGatewayException("INVALID_URL", "缺少视频标识。");
            string viewJson = await GetStringAsync(client,
                "https://api.bilibili.com/x/web-interface/view?bvid=" + Uri.EscapeDataString(bvid),
                ct).ConfigureAwait(false);
            string cid = ExtractCid(viewJson);
            if (string.IsNullOrEmpty(cid))
                throw new NetworkGatewayException("SESSION_FAILED", "无法获取视频音频标识。");
            clean["cid"] = cid;
            clean["qn"] = "64";
            clean["fnval"] = "16";
            clean["fnver"] = "0";
            clean["fourk"] = "0";
        }

        clean["wts"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        string sorted = string.Join("&", clean
            .OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => k.Key + "=" + Uri.EscapeDataString(k.Value)));
        string wRid = Md5Hex(sorted + state.MixinKey);
        clean["w_rid"] = wRid;

        var rebuilt = new UriBuilder(uri.Scheme, uri.Host, uri.Port, uri.AbsolutePath);
        rebuilt.Query = string.Join("&", clean
            .OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => k.Key + "=" + Uri.EscapeDataString(k.Value)));

        var headers = request.Headers ?? new Dictionary<string, string>();
        headers["Cookie"] = state.Cookie;
        headers["Referer"] = "https://www.bilibili.com/";
        headers["User-Agent"] = UserAgent;

        return new FetchRequest
        {
            Url = rebuilt.Uri.ToString(),
            Method = request.Method,
            Headers = headers,
            Body = request.Body,
            MaxBytes = request.MaxBytes,
            TimeoutSeconds = request.TimeoutSeconds,
            SessionKind = "" // already prepared; avoid recursion
        };
    }

    private static async Task<SessionState> GetSessionAsync(HttpClient client, CancellationToken ct)
    {
        lock (CacheGate)
        {
            if (_cached != null && DateTimeOffset.UtcNow - _cachedAt < TimeSpan.FromMinutes(20))
                return _cached;
        }

        string fingerJson = await GetStringAsync(client, FingertipUrl, ct).ConfigureAwait(false);
        string buvid3 = JsonString(fingerJson, "b_3");
        string buvid4 = JsonString(fingerJson, "b_4");
        if (string.IsNullOrEmpty(buvid3))
            throw new NetworkGatewayException("SESSION_FAILED", "无法获取匿名设备标识。");

        string cookie = "buvid3=" + buvid3 + "infoc;" +
            (string.IsNullOrEmpty(buvid4) ? "" : " buvid4=" + buvid4);

        var navReq = new HttpRequestMessage(HttpMethod.Get, NavUrl);
        navReq.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        navReq.Headers.TryAddWithoutValidation("Cookie", cookie);
        string navJson;
        using (HttpResponseMessage navRes = await client.SendAsync(
            navReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            navJson = await navRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }

        string img = FileStem(JsonString(navJson, "img_url"));
        string sub = FileStem(JsonString(navJson, "sub_url"));
        if (string.IsNullOrEmpty(img) || string.IsNullOrEmpty(sub))
            throw new NetworkGatewayException("SESSION_FAILED", "无法获取公开签名密钥。");

        string raw = img + sub;
        var sb = new StringBuilder(32);
        foreach (int i in MixinKeyEncTab)
            if (i < raw.Length) sb.Append(raw[i]);
        string mixin = sb.ToString(0, Math.Min(32, sb.Length));

        var state = new SessionState { Cookie = cookie, MixinKey = mixin };
        lock (CacheGate)
        {
            _cached = state;
            _cachedAt = DateTimeOffset.UtcNow;
        }
        return state;
    }

    private static async Task<string> GetStringAsync(HttpClient client, string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        using HttpResponseMessage res = await client.SendAsync(
            req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    private static string JsonString(string json, string property)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("data", out JsonElement data))
            {
                if (data.TryGetProperty(property, out JsonElement direct) && direct.ValueKind == JsonValueKind.String)
                    return direct.GetString() ?? "";
                if (data.TryGetProperty("wbi_img", out JsonElement wbi) &&
                    wbi.TryGetProperty(property, out JsonElement nested) && nested.ValueKind == JsonValueKind.String)
                    return nested.GetString() ?? "";
            }
        }
        catch (JsonException) { /* fall through */ }
        return "";
    }

    private static string ExtractCid(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("code", out JsonElement code) && code.GetInt32() == 0 &&
                root.TryGetProperty("data", out JsonElement data) &&
                data.TryGetProperty("cid", out JsonElement cid))
                return cid.ToString();
        }
        catch (JsonException) { /* fall through */ }
        return "";
    }

    private static string FileStem(string url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        string name = url.Split('?')[0].Split('/')[^1];
        int dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    private static string StripForbidden(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (char c in value)
            if (c is not ('!' or '\'' or '(' or ')' or '*')) sb.Append(c);
        return sb.ToString();
    }

    private static string Md5Hex(string input)
    {
        byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Plugins.Bilibili;

/// <summary>
/// Built-in MusicHub plug-in: public BiliBili video search, audio-only playback.
/// The plug-in only declares requests and parses JSON; all network I/O, device-id
/// handshake and WBI signing are performed by the host. No user cookie, no login,
/// no DRM bypass. Search results are public videos; playback extracts the DASH audio
/// stream so no video file is kept.
/// </summary>
public sealed class BilibiliPlugin : ISearchSourcePlugin
{
    public string Id => "builtin.bilibili";

    // Legacy direct-resolve is not used: this plug-in goes through Search + PlayInfo.
    public ResolvedStreamInfo Resolve(UrlResolveRequest request) => new ResolvedStreamInfo();

    public PluginCapabilities Capabilities => new PluginCapabilities
    {
        Search = true,
        PlayInfo = true,
        Cover = true
    };

    private const string SearchApi = "https://api.bilibili.com/x/web-interface/wbi/search/type";
    private const string SessionWbi = "BiliWbi";

    public FetchRequest? BuildSearchRequest(SearchQuery query)
    {
        if (query == null) return null;
        string sort = query.Sort ?? "";
        string url;

        if (string.Equals(sort, "ranking", StringComparison.OrdinalIgnoreCase))
        {
            // Music-zone ranking (tid 3). Needs the anonymous device cookie only.
            url = "https://api.bilibili.com/x/web-interface/ranking/v2?rid=3&type=all";
        }
        else if (string.Equals(sort, "popular", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://api.bilibili.com/x/web-interface/popular?ps=20&pn=" +
                  Math.Max(1, query.Page).ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(query.Keyword)) return null;
            string keyword = query.Keyword.Trim();
            url = SearchApi + "?search_type=video&keyword=" + Uri.EscapeDataString(keyword)
                + "&page=" + Math.Max(1, query.Page).ToString(CultureInfo.InvariantCulture);
        }

        return new FetchRequest
        {
            Url = url,
            Method = "GET",
            SessionKind = SessionWbi,
            MaxBytes = 8L * 1024L * 1024L,
            TimeoutSeconds = 15
        };
    }

    public SearchResultPage? ParseSearchResponse(FetchResult result, SearchQuery query)
    {
        var page = new SearchResultPage
        {
            Page = query?.Page ?? 1,
            PageSize = query?.PageSize ?? 20
        };
        if (result == null || result.StatusCode < 200 || result.StatusCode >= 300)
            return page;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(result.Text);
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("code", out JsonElement code) || code.GetInt32() != 0)
                return page;
            if (!root.TryGetProperty("data", out JsonElement data))
                return page;

            string sort = query?.Sort ?? "";
            bool discovery = string.Equals(sort, "ranking", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(sort, "popular", StringComparison.OrdinalIgnoreCase);
            JsonElement items = default;
            if (discovery)
            {
                if (!data.TryGetProperty("list", out items)) return page;
            }
            else if (!data.TryGetProperty("result", out items))
            {
                return page;
            }

            foreach (JsonElement item in items.EnumerateArray())
            {
                string bvid = GetStr(item, "bvid");
                if (string.IsNullOrEmpty(bvid)) continue;
                string title = Decode(GetStr(item, "title"));
                string author = discovery ? Decode(GetOwnerName(item)) : Decode(GetStr(item, "author"));
                string cover = GetStr(item, "pic");
                if (string.IsNullOrEmpty(cover)) cover = GetStr(item, "cover");
                if (!string.IsNullOrEmpty(cover) && cover.StartsWith("//")) cover = "https:" + cover;

                string duration = discovery ? GetNumberStr(item, "duration") : GetStr(item, "duration");
                bool paywalled = discovery
                    ? HasPaywall(item)
                    : GetInt(item, "is_pay") == 1 || GetInt(item, "is_charge_video") == 1;

                page.Items.Add(new SearchResultItem
                {
                    Id = bvid,               // host resolves cid -> audio via BiliPlayUrl session
                    PluginId = Id,
                    Site = discovery ? "B站榜单" : "哔哩哔哩",
                    Title = title,
                    Artist = author,
                    CoverUrl = cover,
                    DurationText = FormatDuration(duration),
                    IsPlayable = true,
                    IsPaywalled = paywalled,
                    RequiresLogin = false,
                    IsTrial = false,
                    Reason = "公开视频 · 仅提取音频"
                });
            }
        }
        catch (JsonException) { /* return empty page on malformed response */ }
        return page;
    }

    // The host BiliPlayUrl session resolves bvid -> cid and returns the DASH audio stream.
    public FetchRequest? BuildPlayInfoRequest(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId)) return null;
        return new FetchRequest
        {
            Url = "https://api.bilibili.com/x/player/wbi/playurl?bvid=" +
                  Uri.EscapeDataString(itemId.Trim()),
            Method = "GET",
            SessionKind = "BiliPlayUrl",
            MaxBytes = 4L * 1024L * 1024L,
            TimeoutSeconds = 20
        };
    }

    public PlayInfo? ParsePlayInfoResponse(FetchResult result, string itemId)
    {
        if (result == null || result.StatusCode < 200 || result.StatusCode >= 300)
            return null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(result.Text);
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("code", out JsonElement code) || code.GetInt32() != 0)
                return null;
            if (!root.TryGetProperty("data", out JsonElement data) ||
                !data.TryGetProperty("dash", out JsonElement dash) ||
                !dash.TryGetProperty("audio", out JsonElement audios))
                return null;

            string? audioUrl = null;
            int bestBitrate = -1;
            foreach (JsonElement a in audios.EnumerateArray())
            {
                int bitrate = GetInt(a, "id");
                string url = GetStr(a, "url");
                if (string.IsNullOrEmpty(url) && a.TryGetProperty("backupUrl", out JsonElement backups)
                    && backups.ValueKind == JsonValueKind.Array && backups.GetArrayLength() > 0)
                    url = backups[0].GetString() ?? "";
                if (!string.IsNullOrEmpty(url) && bitrate > bestBitrate)
                {
                    bestBitrate = bitrate;
                    audioUrl = url;
                }
            }
            if (string.IsNullOrEmpty(audioUrl)) return null;

            return new PlayInfo
            {
                Id = itemId,
                PluginId = Id,
                MediaUrl = audioUrl,
                Kind = PlayMediaKind.Audio,
                Title = "哔哩哔哩音频",
                Artist = "公开视频 · 仅音频",
                FormatHint = "m4a"
            };
        }
        catch (JsonException) { return null; }
    }

    private static string GetStr(JsonElement e, string name)
    {
        return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";
    }

    private static int GetInt(JsonElement e, string name)
    {
        return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number
            && v.TryGetInt32(out int n) ? n : 0;
    }

    private static string GetNumberStr(JsonElement e, string name)
    {
        return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number
            ? v.ToString() : "";
    }

    private static string GetOwnerName(JsonElement e)
    {
        if (!e.TryGetProperty("owner", out JsonElement owner)) return "";
        return GetStr(owner, "name");
    }

    private static bool HasPaywall(JsonElement e)
    {
        if (!e.TryGetProperty("rights", out JsonElement rights)) return false;
        return GetInt(rights, "pay") == 1 || GetInt(rights, "arc_pay") == 1;
    }

    private static string Decode(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        string plain = Regex.Replace(s, "<[^>]+>", "");
        return HttpUtility.HtmlDecode(plain);
    }

    private static string FormatDuration(string seconds)
    {
        if (!double.TryParse(seconds, NumberStyles.Any, CultureInfo.InvariantCulture, out double total)
            || total <= 0) return "";
        int s = (int)total;
        return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" +
               (s % 60).ToString("00", CultureInfo.InvariantCulture);
    }
}

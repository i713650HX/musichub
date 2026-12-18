using System.Globalization;
using System.Text.RegularExpressions;

namespace MusicPlayer.Core;

/// <summary>A single timed lyric line.</summary>
public sealed class LyricLine
{
    public TimeSpan Time { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>
/// Parses standard LRC files ([mm:ss.xx] text), including multiple timestamps per line
/// and optional metadata tags ([ar:], [ti:], [offset:]). Pure logic, no I/O.
/// </summary>
public static class LyricsParser
{
    private static readonly Regex TimeTag = new(
        @"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);

    public static IReadOnlyList<LyricLine> Parse(string? lrc)
    {
        var lines = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(lrc)) return lines;

        int offsetMs = 0;
        foreach (string raw in lrc.Split('\n'))
        {
            string line = raw.Trim('\r', '\n').Trim();
            if (line.Length == 0) continue;

            Match meta = Regex.Match(line, @"\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase);
            if (meta.Success && int.TryParse(meta.Groups[1].Value, out int off))
            {
                offsetMs = off;
                continue;
            }

            MatchCollection tags = TimeTag.Matches(line);
            if (tags.Count == 0) continue; // metadata / comments are ignored

            string text = line.Substring(tags[^1].Index + tags[^1].Length).Trim();
            foreach (Match tag in tags)
            {
                if (!int.TryParse(tag.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int min)) continue;
                if (!int.TryParse(tag.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int sec)) continue;
                double frac = 0;
                if (tag.Groups[3].Success)
                {
                    string f = tag.Groups[3].Value;
                    double scale = f.Length == 1 ? 0.1 : f.Length == 2 ? 0.01 : 0.001;
                    double.TryParse(f, NumberStyles.Any, CultureInfo.InvariantCulture, out frac);
                    frac *= scale;
                }
                double totalMs = (min * 60 + sec + frac) * 1000 + offsetMs;
                if (totalMs < 0) totalMs = 0;
                lines.Add(new LyricLine
                {
                    Time = TimeSpan.FromMilliseconds(totalMs),
                    Text = text
                });
            }
        }

        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return lines;
    }

    /// <summary>Returns the index of the active line, or -1 before the first line.</summary>
    public static int IndexAt(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        if (lines == null || lines.Count == 0) return -1;
        int lo = 0, hi = lines.Count - 1, result = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].Time <= position) { result = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return result;
    }
}

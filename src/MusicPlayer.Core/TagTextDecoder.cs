using System.Text;

namespace MusicPlayer.Core;

/// <summary>
/// Encoding helpers for tag bytes. Strict UTF-8 first, GB18030 as the CJK fallback.
/// </summary>
public static class TagTextDecoder
{
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
    private static readonly Encoding Gb18030 = CreateGb18030();

    private static Encoding CreateGb18030()
    {
        // Field initializers run before the static constructor body, so the
        // provider must be registered here, before GetEncoding is called.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding("GB18030");
    }

    public static string DecodeStrictUtf8ThenGb18030(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Gb18030.GetString(bytes);
        }
    }

    public static string DecodeGb18030(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
        {
            return string.Empty;
        }

        return Gb18030.GetString(bytes);
    }

    public static string DecodeLatin1ThenGb18030(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
        {
            return string.Empty;
        }

        return LooksLikeGb18030(bytes) ? Gb18030.GetString(bytes) : Encoding.Latin1.GetString(bytes);
    }

    /// <summary>
    /// Heuristic: high-bit bytes are rare in plain Latin-1 text but common in GB18030.
    /// </summary>
    public static bool LooksLikeGb18030(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
        {
            return false;
        }

        int high = 0;
        foreach (byte b in bytes)
        {
            if (b >= 0x80)
            {
                high++;
            }
        }

        return high > 0 && (double)high / bytes.Length > 0.2d;
    }

    /// <summary>
    /// Remove replacement characters and control noise, then trim.
    /// </summary>
    public static string Clean(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (c == '\uFFFD' || (char.IsControl(c) && c != '\t'))
            {
                continue;
            }

            builder.Append(c);
        }

        return builder.ToString().Trim();
    }
}

namespace MusicPlayer.Core;

/// <summary>
/// Magic-byte check over the first 64 KB of a file. Extension alone is not trusted.
/// </summary>
public static class FormatSniffer
{
    public const int HeaderBytes = 64 * 1024;

    private static readonly HashSet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".flac", ".m4a", ".mp4", ".aac", ".ogg", ".oga"
    };

    public static IReadOnlyCollection<string> SupportedFileExtensions => SupportedExtensions;

    public static bool IsSupportedExtension(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return SupportedExtensions.Contains(Path.GetExtension(path));
    }

    public static AudioFormatKind Detect(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !IsSupportedExtension(path))
        {
            return AudioFormatKind.Unsupported;
        }

        byte[] head;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[HeaderBytes];
            int read = stream.Read(buffer, 0, buffer.Length);
            head = new byte[read];
            Array.Copy(buffer, head, read);
        }
        catch (Exception)
        {
            return AudioFormatKind.Unsupported;
        }

        return DetectFromBytes(head, Path.GetExtension(path));
    }

    public static AudioFormatKind DetectFromBytes(ReadOnlySpan<byte> head, string? extension = null)
    {
        if (head.Length >= 3 && Ascii(head, 0, 3) == "ID3")
        {
            return AudioFormatKind.Mp3;
        }

        if (head.Length >= 2 && head[0] == 0xFF)
        {
            // ADTS AAC frames use 0xFFF1 / 0xFFF9. Check them before the wider
            // 0xFFE0-0xFFFF MPEG frame sync mask, which would otherwise win.
            if (head[1] == 0xF1 || head[1] == 0xF9)
            {
                return AudioFormatKind.Aac;
            }

            if ((head[1] & 0xE0) == 0xE0)
            {
                return AudioFormatKind.Mp3;
            }
        }

        if (head.Length >= 12 && Ascii(head, 0, 4) == "RIFF" && Ascii(head, 8, 4) == "WAVE")
        {
            return AudioFormatKind.Wav;
        }

        if (head.Length >= 4 && Ascii(head, 0, 4) == "fLaC")
        {
            return AudioFormatKind.Flac;
        }

        if (head.Length >= 4 && Ascii(head, 0, 4) == "OggS")
        {
            return ContainsAscii(head, "vorbis") ? AudioFormatKind.OggVorbis : AudioFormatKind.Unsupported;
        }

        if (head.Length >= 8 && Ascii(head, 4, 4) == "ftyp")
        {
            string brand = head.Length >= 12 ? Ascii(head, 8, 4) : string.Empty;
            if (brand.Contains("M4A", StringComparison.Ordinal))
            {
                return AudioFormatKind.M4A;
            }

            if (!string.IsNullOrEmpty(extension) && extension.Equals(".m4a", StringComparison.OrdinalIgnoreCase))
            {
                return AudioFormatKind.M4A;
            }

            return AudioFormatKind.Mp4;
        }

        return AudioFormatKind.Unsupported;
    }

    private static string Ascii(ReadOnlySpan<byte> data, int offset, int count)
    {
        if (offset < 0 || count < 0 || offset + count > data.Length)
        {
            return string.Empty;
        }

        return System.Text.Encoding.ASCII.GetString(data.Slice(offset, count));
    }

    private static bool ContainsAscii(ReadOnlySpan<byte> data, string needle)
    {
        if (needle.Length == 0 || data.Length < needle.Length)
        {
            return false;
        }

        for (int i = 0; i <= data.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (data[i + j] != (byte)needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }
}

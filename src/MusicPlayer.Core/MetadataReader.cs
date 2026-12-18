using System.Text;

namespace MusicPlayer.Core;

public sealed class TrackMetadata
{
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string Album { get; set; } = string.Empty;
    public TimeSpan Duration { get; set; }
}

/// <summary>
/// TagLibSharp based reader with explicit CJK byte-level fallbacks.
/// </summary>
public static class MetadataReader
{
    public static TrackMetadata Read(string path, AudioFormatKind kind)
    {
        string fileName = Path.GetFileNameWithoutExtension(path);
        var result = new TrackMetadata
        {
            Title = fileName,
            Artist = "未知艺术家",
            Album = "未知专辑"
        };

        try
        {
            AppBootstrap.Init();
            using (TagLib.File file = TagLib.File.Create(path, TagLib.ReadStyle.Average))
            {
                TagLib.Tag tag = file.Tag;
                string title = TagTextDecoder.Clean(tag.Title);
                string artist = TagTextDecoder.Clean(tag.FirstPerformer ?? First(tag.Performers));
                string album = TagTextDecoder.Clean(tag.Album);

                if (kind == AudioFormatKind.Mp3)
                {
                    if (TryId3v2Text(path, "TIT2", "TT2", out string? rawTitle))
                    {
                        title = TagTextDecoder.Clean(rawTitle);
                    }

                    if (TryId3v2Text(path, "TPE1", "TP1", out string? rawArtist))
                    {
                        artist = TagTextDecoder.Clean(rawArtist);
                    }

                    if (TryId3v2Text(path, "TALB", "TAL", out string? rawAlbum))
                    {
                        album = TagTextDecoder.Clean(rawAlbum);
                    }
                }

                if (kind == AudioFormatKind.Flac || kind == AudioFormatKind.OggVorbis)
                {
                    if (TryVorbisComment(path, kind, "TITLE", out string? vTitle))
                    {
                        title = TagTextDecoder.Clean(vTitle);
                    }

                    if (TryVorbisComment(path, kind, "ARTIST", out string? vArtist))
                    {
                        artist = TagTextDecoder.Clean(vArtist);
                    }

                    if (TryVorbisComment(path, kind, "ALBUM", out string? vAlbum))
                    {
                        album = TagTextDecoder.Clean(vAlbum);
                    }
                }

                if (kind == AudioFormatKind.M4A || kind == AudioFormatKind.Mp4)
                {
                    if (TryM4aText(path, "\u00A9nam", out string? mTitle))
                    {
                        title = TagTextDecoder.Clean(mTitle);
                    }

                    if (TryM4aText(path, "\u00A9ART", out string? mArtist))
                    {
                        artist = TagTextDecoder.Clean(mArtist);
                    }

                    if (TryM4aText(path, "\u00A9alb", out string? mAlbum))
                    {
                        album = TagTextDecoder.Clean(mAlbum);
                    }
                }

                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(artist) || string.IsNullOrEmpty(album))
                {
                    if (TryId3v1(path, out string v1Title, out string v1Artist, out string v1Album))
                    {
                        if (string.IsNullOrEmpty(title)) title = v1Title;
                        if (string.IsNullOrEmpty(artist)) artist = v1Artist;
                        if (string.IsNullOrEmpty(album)) album = v1Album;
                    }
                }

                result.Title = string.IsNullOrEmpty(title) ? fileName : title;
                result.Artist = string.IsNullOrEmpty(artist) ? "未知艺术家" : artist;
                result.Album = string.IsNullOrEmpty(album) ? "未知专辑" : album;
                result.Duration = file.Properties.Duration > TimeSpan.Zero
                    ? file.Properties.Duration
                    : TimeSpan.Zero;
            }
        }
        catch (Exception)
        {
            // Fallbacks above are already populated.
        }

        return result;
    }

    private static string First(IEnumerable<string>? values)
    {
        if (values == null)
        {
            return string.Empty;
        }

        foreach (string value in values)
        {
            return value;
        }

        return string.Empty;
    }

    private static byte[] ReadPrefix(string path, int maxBytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[maxBytes];
        int read = stream.Read(buffer, 0, buffer.Length);
        var result = new byte[read];
        Array.Copy(buffer, result, read);
        return result;
    }

    private static string Latin1(ReadOnlySpan<byte> data, int offset, int count)
    {
        if (offset < 0 || count < 0 || offset + count > data.Length)
        {
            return string.Empty;
        }

        return Encoding.Latin1.GetString(data.Slice(offset, count));
    }

    private static int Synchsafe(byte b0, byte b1, byte b2, byte b3)
    {
        return ((b0 & 0x7F) << 21) | ((b1 & 0x7F) << 14) | ((b2 & 0x7F) << 7) | (b3 & 0x7F);
    }

    private static void ReadExactly(Stream stream, byte[] buffer, int count)
    {
        int done = 0;
        while (done < count)
        {
            int read = stream.Read(buffer, done, count - done);
            if (read <= 0)
            {
                break;
            }

            done += read;
        }
    }

    private static bool TryId3v2Text(string path, string id3v24Id, string id3v22Id, out string? value)
    {
        value = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[10];
            if (stream.Read(header, 0, 10) < 10)
            {
                return false;
            }

            if (header[0] != (byte)'I' || header[1] != (byte)'D' || header[2] != (byte)'3')
            {
                return false;
            }

            int version = header[3];
            long tagSize = Synchsafe(header[6], header[7], header[8], header[9]);
            if ((header[5] & 0x10) != 0)
            {
                tagSize += 10;
            }

            long end = Math.Min(stream.Length, 10L + tagSize);
            stream.Position = 10;
            while (stream.Position + 10 <= end)
            {
                var frameHeader = new byte[10];
                ReadExactly(stream, frameHeader, 10);
                if (frameHeader[0] == 0)
                {
                    break;
                }

                string frameId = Encoding.Latin1.GetString(frameHeader, 0, 4);
                int frameSize = version >= 4
                    ? Synchsafe(frameHeader[4], frameHeader[5], frameHeader[6], frameHeader[7])
                    : (frameHeader[4] << 24) | (frameHeader[5] << 16) | (frameHeader[6] << 8) | frameHeader[7];

                if (frameSize <= 0 || frameSize > 4 * 1024 * 1024 || stream.Position + frameSize > stream.Length)
                {
                    break;
                }

                bool wanted = frameId.Equals(id3v24Id, StringComparison.Ordinal)
                    || (version == 2 && frameId.Equals(id3v22Id, StringComparison.Ordinal));
                if (wanted)
                {
                    var content = new byte[frameSize];
                    ReadExactly(stream, content, frameSize);
                    if (content.Length == 0)
                    {
                        return false;
                    }

                    byte encodingByte = content[0];
                    byte[] text = new byte[content.Length - 1];
                    Array.Copy(content, 1, text, 0, text.Length);

                    value = encodingByte switch
                    {
                        0 => TagTextDecoder.DecodeLatin1ThenGb18030(text),
                        1 => DecodeUtf16(text, streamByteOrderLittleEndian: true),
                        2 => DecodeUtf16(text, streamByteOrderLittleEndian: false),
                        _ => TagTextDecoder.DecodeStrictUtf8ThenGb18030(text)
                    };
                    return true;
                }

                stream.Position += frameSize;
            }
        }
        catch (Exception)
        {
            return false;
        }

        return false;
    }

    private static string DecodeUtf16(byte[] bytes, bool streamByteOrderLittleEndian)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        return streamByteOrderLittleEndian
            ? Encoding.Unicode.GetString(bytes)
            : Encoding.BigEndianUnicode.GetString(bytes);
    }

    private static bool TryId3v1(string path, out string title, out string artist, out string album)
    {
        title = string.Empty;
        artist = string.Empty;
        album = string.Empty;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < 128)
            {
                return false;
            }

            stream.Position = stream.Length - 128;
            var buffer = new byte[128];
            ReadExactly(stream, buffer, 128);
            if (buffer[0] != (byte)'T' || buffer[1] != (byte)'A' || buffer[2] != (byte)'G')
            {
                return false;
            }

            title = CleanFixed(buffer, 3, 30);
            artist = CleanFixed(buffer, 33, 30);
            album = CleanFixed(buffer, 63, 30);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string CleanFixed(byte[] buffer, int offset, int length)
    {
        int end = offset;
        while (end < offset + length && buffer[end] != 0 && buffer[end] != 0x20)
        {
            end++;
        }

        byte[] text = new byte[end - offset];
        Array.Copy(buffer, offset, text, 0, text.Length);
        return TagTextDecoder.Clean(TagTextDecoder.DecodeGb18030(text));
    }

    private static int ReadLe32(byte[] data, int offset)
    {
        if (offset < 0 || offset + 4 > data.Length)
        {
            return 0;
        }

        return data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
    }

    private static long ReadBe32(byte[] data, int offset)
    {
        if (offset < 0 || offset + 4 > data.Length)
        {
            return 0;
        }

        return ((long)data[offset] << 24) | ((long)data[offset + 1] << 16)
            | ((long)data[offset + 2] << 8) | data[offset + 3];
    }

    private static long ReadBe64(byte[] data, int offset)
    {
        if (offset < 0 || offset + 8 > data.Length)
        {
            return 0;
        }

        long value = 0;
        for (int i = 0; i < 8; i++)
        {
            value = (value << 8) | data[offset + i];
        }

        return value;
    }

    private static int IndexOf(byte[] data, byte[] pattern)
    {
        if (pattern.Length == 0 || data.Length < pattern.Length)
        {
            return -1;
        }

        for (int i = 0; i <= data.Length - pattern.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < pattern.Length; j++)
            {
                if (data[i + j] != pattern[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool TryVorbisComment(string path, AudioFormatKind kind, string key, out string? value)
    {
        value = null;
        try
        {
            byte[] data = ReadPrefix(path, kind == AudioFormatKind.Flac ? 1024 * 1024 : 256 * 1024);
            int offset = -1;
            if (kind == AudioFormatKind.Flac && data.Length >= 4 && Latin1(data, 0, 4) == "fLaC")
            {
                int position = 4;
                while (position + 4 <= data.Length)
                {
                    byte blockHeader = data[position];
                    int blockLength = data[position + 1] | (data[position + 2] << 8) | (data[position + 3] << 16);
                    position += 4;
                    if ((blockHeader & 0x7F) == 4)
                    {
                        offset = position;
                        break;
                    }

                    position += blockLength;
                    if ((blockHeader & 0x80) != 0)
                    {
                        break;
                    }
                }
            }
            else if (kind == AudioFormatKind.OggVorbis)
            {
                byte[] marker = Encoding.ASCII.GetBytes("\u0003vorbis");
                int index = IndexOf(data, marker);
                if (index >= 0)
                {
                    offset = index + marker.Length;
                }
            }

            if (offset < 0)
            {
                return false;
            }

            int vendorLength = ReadLe32(data, offset);
            int cursor = offset + 4 + vendorLength;
            int count = ReadLe32(data, cursor);
            cursor += 4;
            for (int i = 0; i < count && cursor + 4 <= data.Length; i++)
            {
                int length = ReadLe32(data, cursor);
                cursor += 4;
                if (length < 0 || cursor + length > data.Length)
                {
                    break;
                }

                string comment = TagTextDecoder.DecodeStrictUtf8ThenGb18030(
                    data.AsSpan(cursor, length).ToArray());
                cursor += length;
                int equals = comment.IndexOf('=');
                if (equals <= 0)
                {
                    continue;
                }

                if (comment.Substring(0, equals).Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    value = comment.Substring(equals + 1);
                    return true;
                }
            }
        }
        catch (Exception)
        {
            return false;
        }

        return false;
    }

    private static bool TryM4aText(string path, string atomName, out string? value)
    {
        value = null;
        try
        {
            byte[] data = ReadPrefix(path, 1024 * 1024);
            return FindM4aAtom(data, 0, data.Length, atomName, 0, out value);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool FindM4aAtom(byte[] data, int start, int end, string atomName, int depth, out string? value)
    {
        value = null;
        if (depth > 6)
        {
            return false;
        }

        int position = start;
        while (position + 8 <= end)
        {
            long size = ReadBe32(data, position);
            string type = Latin1(data, position + 4, 4);
            int headerSize = 8;
            if (size == 1)
            {
                size = ReadBe64(data, position + 8);
                headerSize = 16;
            }

            if (size <= 0 || position + size > end)
            {
                return false;
            }

            int contentStart = position + headerSize;
            int contentEnd = (int)(position + size);
            if (type == atomName && FindM4aData(data, contentStart, contentEnd, out value))
            {
                return true;
            }

            int childStart = string.Equals(type, "meta", StringComparison.Ordinal) ? contentStart + 4 : contentStart;
            if (childStart < contentEnd
                && FindM4aAtom(data, childStart, contentEnd, atomName, depth + 1, out value))
            {
                return true;
            }

            position = contentEnd;
        }

        return false;
    }

    private static bool FindM4aData(byte[] data, int start, int end, out string? value)
    {
        value = null;
        int position = start;
        while (position + 8 <= end)
        {
            long size = ReadBe32(data, position);
            string type = Latin1(data, position + 4, 4);
            int headerSize = 8;
            if (size == 1)
            {
                size = ReadBe64(data, position + 8);
                headerSize = 16;
            }

            if (size <= 0 || position + size > end)
            {
                return false;
            }

            if (type == "data")
            {
                int textStart = position + headerSize + 8;
                int textEnd = (int)(position + size);
                if (textStart < textEnd)
                {
                    value = TagTextDecoder.DecodeStrictUtf8ThenGb18030(
                        data.AsSpan(textStart, textEnd - textStart).ToArray());
                    return true;
                }
            }

            position += (int)size;
        }

        return false;
    }
}

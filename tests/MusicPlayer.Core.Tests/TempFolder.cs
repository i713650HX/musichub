namespace MusicPlayer.Core.Tests;

internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Root = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "mptest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string File(string name, byte[] content)
    {
        string path = System.IO.Path.Combine(Root, name);
        System.IO.File.WriteAllBytes(path, content);
        return path;
    }

    public string StatePath(string name = "state.json")
    {
        return System.IO.Path.Combine(Root, name);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception)
        {
            // Best effort.
        }
    }
}

internal static class Binary
{
    public static byte[] Ascii(string value)
    {
        return System.Text.Encoding.ASCII.GetBytes(value);
    }

    public static byte[] Concat(params byte[][] parts)
    {
        int length = 0;
        foreach (byte[] part in parts)
        {
            length += part.Length;
        }

        var result = new byte[length];
        int offset = 0;
        foreach (byte[] part in parts)
        {
            Array.Copy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }

        return result;
    }

    public static byte[] Le32(int value)
    {
        return new byte[]
        {
            (byte)value,
            (byte)(value >> 8),
            (byte)(value >> 16),
            (byte)(value >> 24)
        };
    }

    /// <summary>
    /// Minimal valid PCM WAV header with no tags and no samples.
    /// </summary>
    public static byte[] EmptyWav()
    {
        return WavWithSamples(0);
    }

    /// <summary>
    /// 8-bit mono PCM at 8000 Hz; sampleCount / 8000 gives the duration in seconds.
    /// </summary>
    public static byte[] WavWithSamples(int sampleCount)
    {
        byte[] header = Binary.Ascii("RIFF");
        byte[] riffSize = Binary.Le32(36 + sampleCount);
        byte[] wave = Binary.Ascii("WAVEfmt ");
        byte[] fmtSize = Binary.Le32(16);
        byte[] fmt = new byte[]
        {
            0x01, 0x00, // PCM
            0x01, 0x00, // mono
            0x40, 0x1F, 0x00, 0x00, // 8000 Hz
            0x40, 0x1F, 0x00, 0x00, // byte rate
            0x01, 0x00, // block align
            0x08, 0x00 // 8 bit
        };
        byte[] dataId = Binary.Ascii("data");
        byte[] dataSize = Binary.Le32(sampleCount);
        byte[] samples = new byte[sampleCount];
        return Binary.Concat(header, riffSize, wave, fmtSize, fmt, dataId, dataSize, samples);
    }
}

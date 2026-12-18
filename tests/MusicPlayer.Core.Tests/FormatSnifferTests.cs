namespace MusicPlayer.Core.Tests;

public sealed class FormatSnifferTests
{
    [Fact]
    public void DetectsMp3ById3Header()
    {
        using var folder = new TempFolder();
        string path = folder.File("song.mp3", Binary.Concat(Binary.Ascii("ID3"), new byte[64]));

        Assert.Equal(AudioFormatKind.Mp3, FormatSniffer.Detect(path));
    }

    [Fact]
    public void DetectsMp3ByFrameSync()
    {
        using var folder = new TempFolder();
        string path = folder.File("song.mp3", new byte[] { 0xFF, 0xFB, 0x90, 0x64 });

        Assert.Equal(AudioFormatKind.Mp3, FormatSniffer.Detect(path));
    }

    [Fact]
    public void DetectsWavFlacOggAndM4a()
    {
        using var folder = new TempFolder();
        Assert.Equal(AudioFormatKind.Wav, FormatSniffer.Detect(folder.File("a.wav", Binary.EmptyWav())));
        Assert.Equal(
            AudioFormatKind.Flac,
            FormatSniffer.Detect(folder.File("a.flac", Binary.Concat(Binary.Ascii("fLaC"), new byte[8]))));
        Assert.Equal(
            AudioFormatKind.OggVorbis,
            FormatSniffer.Detect(folder.File("a.ogg", Binary.Concat(Binary.Ascii("OggS"), new byte[20], Binary.Ascii("vorbis")))));
        Assert.Equal(
            AudioFormatKind.M4A,
            FormatSniffer.Detect(folder.File(
                "a.m4a",
                Binary.Concat(new byte[4], Binary.Ascii("ftypM4A "), new byte[8]))));
    }

    [Fact]
    public void OggWithoutVorbisMarker_IsUnsupported()
    {
        using var folder = new TempFolder();
        string path = folder.File("a.oga", Binary.Concat(Binary.Ascii("OggS"), new byte[40], Binary.Ascii("OpusHead")));

        Assert.Equal(AudioFormatKind.Unsupported, FormatSniffer.Detect(path));
    }

    [Fact]
    public void DetectsAacBeforeMpegFrameMask()
    {
        using var folder = new TempFolder();
        string path = folder.File("a.aac", new byte[] { 0xFF, 0xF1, 0x50, 0x80 });

        Assert.Equal(AudioFormatKind.Aac, FormatSniffer.Detect(path));
    }

    [Theory]
    [InlineData("a.wma")]
    [InlineData("a.ape")]
    [InlineData("a.aiff")]
    [InlineData("a.mid")]
    [InlineData("a.opus")]
    [InlineData("a.alac")]
    [InlineData("a.txt")]
    public void ExplicitlyUnsupportedExtensions_ReturnUnsupported(string fileName)
    {
        using var folder = new TempFolder();
        string path = folder.File(fileName, Binary.Concat(Binary.Ascii("ID3"), new byte[16]));

        Assert.Equal(AudioFormatKind.Unsupported, FormatSniffer.Detect(path));
    }

    [Fact]
    public void GarbageContentInSupportedExtension_IsUnsupported()
    {
        using var folder = new TempFolder();
        string path = folder.File("broken.mp3", new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 });

        Assert.Equal(AudioFormatKind.Unsupported, FormatSniffer.Detect(path));
    }

    [Fact]
    public void MissingFile_IsUnsupported()
    {
        Assert.Equal(AudioFormatKind.Unsupported, FormatSniffer.Detect(@"C:\nope\missing.mp3"));
    }

    [Fact]
    public void DetectFromBytes_DoesNotNeedAFile()
    {
        byte[] wav = Binary.EmptyWav();
        Assert.Equal(AudioFormatKind.Wav, FormatSniffer.DetectFromBytes(wav));
    }
}

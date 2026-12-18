namespace MusicPlayer.Core.Tests;

public sealed class MetadataReaderTests
{
    [Fact]
    public void MissingTags_FallBackToFileNameAndChineseDefaults()
    {
        AppBootstrap.Init();
        using var folder = new TempFolder();
        string path = folder.File("Untitled Track.wav", Binary.EmptyWav());

        TrackMetadata metadata = MetadataReader.Read(path, AudioFormatKind.Wav);

        Assert.Equal("Untitled Track", metadata.Title);
        Assert.Equal("未知艺术家", metadata.Artist);
        Assert.Equal("未知专辑", metadata.Album);
    }

    [Fact]
    public void CleanText_RemovesReplacementCharactersAndTrims()
    {
        Assert.Equal("hello", TagTextDecoder.Clean("  hello  "));
        Assert.Equal("title", TagTextDecoder.Clean("\uFFFDtitle\uFFFD"));
        Assert.Equal(string.Empty, TagTextDecoder.Clean(null));
    }

    [Fact]
    public void StrictUtf8ThenGb18030_DecodesChineseBytes()
    {
        byte[] invalidUtf8 = System.Text.Encoding.GetEncoding("GB18030").GetBytes("夜曲");

        string decoded = TagTextDecoder.DecodeStrictUtf8ThenGb18030(invalidUtf8);

        Assert.Equal("夜曲", decoded);
    }

    [Fact]
    public void AppBootstrap_Init_IsIdempotent()
    {
        AppBootstrap.Init();
        AppBootstrap.Init();

        Assert.NotNull(System.Text.Encoding.GetEncoding("GB18030"));
    }
}

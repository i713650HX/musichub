namespace MusicPlayer.Core.Tests;

public sealed class LyricsParserTests
{
    [Fact]
    public void Parse_StandardLrc_ReturnsTimedLines()
    {
        string lrc = "[ti:Test]\n[ar:Artist]\n[00:12.50]first line\n[00:15.00]second line\n[01:02.25]third";
        var lines = LyricsParser.Parse(lrc);

        Assert.Equal(3, lines.Count);
        Assert.Equal(TimeSpan.FromSeconds(12.5), lines[0].Time);
        Assert.Equal("first line", lines[0].Text);
        Assert.Equal("third", lines[2].Text);
    }

    [Fact]
    public void Parse_MultipleTimestamps_AndOffset()
    {
        string lrc = "[offset:500]\n[00:01.00][00:03.00]same text";
        var lines = LyricsParser.Parse(lrc);

        Assert.Equal(2, lines.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), lines[0].Time);
        Assert.Equal(TimeSpan.FromMilliseconds(3500), lines[1].Time);
        Assert.All(lines, l => Assert.Equal("same text", l.Text));
    }

    [Fact]
    public void Parse_NegativeOffsetClampsToZero()
    {
        var lines = LyricsParser.Parse("[offset:-100]\n[00:00.05]x");
        Assert.Single(lines);
        Assert.Equal(TimeSpan.Zero, lines[0].Time);
    }

    [Fact]
    public void IndexAt_BinarySearch_ReturnsActiveLine()
    {
        var lines = LyricsParser.Parse("[00:01.00]a\n[00:02.00]b\n[00:03.00]c");
        Assert.Equal(-1, LyricsParser.IndexAt(lines, TimeSpan.Zero));
        Assert.Equal(0, LyricsParser.IndexAt(lines, TimeSpan.FromSeconds(1)));
        Assert.Equal(1, LyricsParser.IndexAt(lines, TimeSpan.FromSeconds(2.5)));
        Assert.Equal(2, LyricsParser.IndexAt(lines, TimeSpan.FromMinutes(5)));
        Assert.Equal(-1, LyricsParser.IndexAt(Array.Empty<LyricLine>(), TimeSpan.Zero));
    }

    [Fact]
    public void Parse_NullOrEmpty_ReturnsEmpty()
    {
        Assert.Empty(LyricsParser.Parse(null));
        Assert.Empty(LyricsParser.Parse(""));
        Assert.Empty(LyricsParser.Parse("[ar:only metadata]"));
    }
}

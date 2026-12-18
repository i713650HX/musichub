namespace MusicPlayer.Core.Tests;

public sealed class PathIdentityTests
{
    [Fact]
    public void ComputeId_IsCaseInsensitive_OnWindowsStylePaths()
    {
        string left = PathIdentity.ComputeId(@"C:\Music\Album\Song.mp3");
        string right = PathIdentity.ComputeId(@"c:\music\album\song.mp3");

        Assert.Equal(left, right, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void ComputeId_IsStable_AndHasSha256Length()
    {
        const string path = @"C:\Music\Song.mp3";

        string first = PathIdentity.ComputeId(path);
        string second = PathIdentity.ComputeId(path);

        Assert.Equal(first, second);
        Assert.Equal(64, first.Length);
        Assert.All(first, c => Assert.Contains(c, "0123456789ABCDEF"));
    }

    [Fact]
    public void ComputeId_DifferentPaths_ProduceDifferentIds()
    {
        Assert.NotEqual(
            PathIdentity.ComputeId(@"C:\Music\A.mp3"),
            PathIdentity.ComputeId(@"C:\Music\B.mp3"));
    }

    [Fact]
    public void Replace_DeduplicatesById()
    {
        var library = new LibraryService();
        string id = PathIdentity.ComputeId(@"C:\Music\Song.mp3");

        library.Replace(new[]
        {
            new Track { Id = id, Path = @"C:\Music\Song.mp3", Title = "first" },
            new Track { Id = id.ToLowerInvariant(), Path = @"C:\Music\Song.mp3", Title = "second" }
        });

        Assert.Single(library.Tracks);
        Assert.Equal("first", library.Tracks[0].Title);
    }
}

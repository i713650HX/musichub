namespace MusicPlayer.Core.Tests;

public sealed class PlayModeControllerTests
{
    private static readonly string[] Ids = { "a", "b", "c" };

    [Fact]
    public void Sequential_MovesForward_AndStopsAtEnd()
    {
        Assert.Equal("b", PlayModeController.ResolveNext(Ids, "a", PlayMode.Sequential, false));
        Assert.Equal("c", PlayModeController.ResolveNext(Ids, "b", PlayMode.Sequential, true));
        Assert.Null(PlayModeController.ResolveNext(Ids, "c", PlayMode.Sequential, false));
    }

    [Fact]
    public void RepeatOne_NaturalEndRepeats_ButManualNextAdvances()
    {
        Assert.Equal("b", PlayModeController.ResolveNext(Ids, "b", PlayMode.RepeatOne, false));
        Assert.Equal("c", PlayModeController.ResolveNext(Ids, "b", PlayMode.RepeatOne, true));
    }

    [Fact]
    public void RepeatAll_WrapsAtEnd()
    {
        Assert.Equal("a", PlayModeController.ResolveNext(Ids, "c", PlayMode.RepeatAll, false));
        Assert.Equal("b", PlayModeController.ResolveNext(Ids, "a", PlayMode.RepeatAll, true));
    }

    [Fact]
    public void Shuffle_NeverReturnsCurrent_WhenMoreThanOneTrackIsPlayable()
    {
        var random = new Random(7);
        for (int i = 0; i < 50; i++)
        {
            string? next = PlayModeController.ResolveNext(Ids, "b", PlayMode.Shuffle, false, null, random);
            Assert.NotNull(next);
            Assert.Contains(next!, Ids);
            Assert.NotEqual("b", next);
        }
    }

    [Fact]
    public void Shuffle_WithSingleTrack_StopsOnNaturalEnd()
    {
        Assert.Null(PlayModeController.ResolveNext(new[] { "only" }, "only", PlayMode.Shuffle, false));
        Assert.Equal("only", PlayModeController.ResolveNext(new[] { "only" }, "only", PlayMode.Shuffle, true));
    }

    [Fact]
    public void UnplayableTracks_AreSkipped_InEveryMode()
    {
        bool Playable(string id) => id != "b";

        Assert.Equal("c", PlayModeController.ResolveNext(Ids, "a", PlayMode.Sequential, false, Playable));
        Assert.Equal("a", PlayModeController.ResolveNext(Ids, "c", PlayMode.RepeatAll, false, Playable));
        Assert.Equal("a", PlayModeController.ResolveNext(Ids, "b", PlayMode.RepeatOne, true, Playable));
        Assert.All(Enumerable.Range(0, 20), _ =>
        {
            string? next = PlayModeController.ResolveNext(Ids, "a", PlayMode.Shuffle, false, Playable, Random.Shared);
            Assert.NotNull(next);
            Assert.NotEqual("b", next);
        });
    }

    [Fact]
    public void UnknownCurrent_StartsAtFirstPlayable()
    {
        Assert.Equal("a", PlayModeController.ResolveNext(Ids, "missing", PlayMode.Sequential, false));
    }

    [Fact]
    public void Previous_WrapsOnlyForLoopingModes()
    {
        Assert.Null(PlayModeController.ResolvePrevious(Ids, "a", PlayMode.Sequential));
        Assert.Equal("c", PlayModeController.ResolvePrevious(Ids, "a", PlayMode.RepeatAll));
        Assert.Equal("b", PlayModeController.ResolvePrevious(Ids, "c", PlayMode.Sequential));
    }

    [Fact]
    public void EmptyQueue_ReturnsNull()
    {
        Assert.Null(PlayModeController.ResolveNext(Array.Empty<string>(), null, PlayMode.RepeatAll, true));
    }
}

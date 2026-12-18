namespace MusicPlayer.Core.Tests;

public sealed class QueueServiceTests
{
    [Fact]
    public void EnqueueEnd_AppendsAndRaisesEvent()
    {
        var queue = new QueueService();
        int events = 0;
        queue.QueueChanged += (_, _) => events++;

        queue.Enqueue(new[] { "a", "b" }, QueueInsertPosition.End);
        queue.Enqueue(new[] { "c" }, QueueInsertPosition.End);

        Assert.Equal(new[] { "a", "b", "c" }, queue.TrackIds);
        Assert.Equal(2, events);
    }

    [Fact]
    public void EnqueueNext_InsertsAtHead()
    {
        var queue = new QueueService();
        queue.Enqueue(new[] { "a", "b" }, QueueInsertPosition.End);

        queue.Enqueue(new[] { "next" }, QueueInsertPosition.Next);

        Assert.Equal(new[] { "next", "a", "b" }, queue.TrackIds);
    }

    [Fact]
    public void RemoveAt_ReturnsFalseForInvalidIndex()
    {
        var queue = new QueueService();
        queue.Enqueue(new[] { "a" }, QueueInsertPosition.End);

        Assert.False(queue.RemoveAt(-1));
        Assert.False(queue.RemoveAt(5));
        Assert.True(queue.RemoveAt(0));
        Assert.Empty(queue.TrackIds);
    }

    [Fact]
    public void Move_ReordersWithoutLosingItems()
    {
        var queue = new QueueService();
        queue.Enqueue(new[] { "a", "b", "c" }, QueueInsertPosition.End);

        queue.Move(2, 0);
        Assert.Equal(new[] { "c", "a", "b" }, queue.TrackIds);

        queue.Move(0, 2);
        Assert.Equal(new[] { "a", "b", "c" }, queue.TrackIds);
    }

    [Fact]
    public void Move_OutOfRange_IsNoOp()
    {
        var queue = new QueueService();
        queue.Enqueue(new[] { "a", "b" }, QueueInsertPosition.End);

        queue.Move(0, 99);
        queue.Move(-1, 0);

        Assert.Equal(new[] { "a", "b" }, queue.TrackIds);
    }

    [Fact]
    public void Clear_RemovesEverything()
    {
        var queue = new QueueService();
        queue.Enqueue(new[] { "a", "b" }, QueueInsertPosition.End);

        queue.Clear();

        Assert.Empty(queue.TrackIds);
    }
}

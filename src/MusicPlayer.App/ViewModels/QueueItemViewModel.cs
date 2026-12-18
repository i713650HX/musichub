namespace MusicPlayer.App.ViewModels
{
    // Immutable row in the play queue panel.
    public sealed class QueueItemViewModel
    {
        public QueueItemViewModel(string trackId, int index, string title)
        {
            TrackId = trackId;
            Index = index;
            Title = title;
        }

        public string TrackId { get; private set; }
        public int Index { get; private set; }
        public string Title { get; private set; }
    }
}

namespace MusicPlayer.Core;

public sealed class QueueService : IQueueService
{
    private readonly object _gate = new object();
    private readonly List<string> _ids = new List<string>();

    public event EventHandler? QueueChanged;

    public IReadOnlyList<string> TrackIds
    {
        get
        {
            lock (_gate)
            {
                return _ids.ToArray();
            }
        }
    }

    public void Enqueue(IEnumerable<string> ids, QueueInsertPosition pos)
    {
        if (ids == null)
        {
            return;
        }

        var incoming = ids.Where(id => !string.IsNullOrEmpty(id)).ToList();
        if (incoming.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            if (pos == QueueInsertPosition.Next)
            {
                _ids.InsertRange(0, incoming);
            }
            else
            {
                _ids.AddRange(incoming);
            }
        }

        RaiseChanged();
    }

    public bool RemoveAt(int index)
    {
        lock (_gate)
        {
            if (index < 0 || index >= _ids.Count)
            {
                return false;
            }

            _ids.RemoveAt(index);
        }

        RaiseChanged();
        return true;
    }

    public void Move(int fromIndex, int toIndex)
    {
        lock (_gate)
        {
            if (fromIndex < 0 || fromIndex >= _ids.Count || toIndex < 0 || toIndex >= _ids.Count)
            {
                return;
            }

            if (fromIndex == toIndex)
            {
                return;
            }

            string id = _ids[fromIndex];
            _ids.RemoveAt(fromIndex);
            _ids.Insert(Math.Min(toIndex, _ids.Count), id);
        }

        RaiseChanged();
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_ids.Count == 0)
            {
                return;
            }

            _ids.Clear();
        }

        RaiseChanged();
    }

    private void RaiseChanged()
    {
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }
}

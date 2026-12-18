namespace MusicPlayer.Core;

/// <summary>
/// Small in-memory LRU cache with TTL and negative entries for empty search results.
/// </summary>
internal sealed class OnlineSearchCache
{
    private readonly object _gate = new object();
    private readonly LinkedList<CacheEntry> _order = new LinkedList<CacheEntry>();
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _map =
        new Dictionary<string, LinkedListNode<CacheEntry>>(StringComparer.OrdinalIgnoreCase);
    private readonly int _maxEntries;
    private readonly TimeSpan _ttl;

    public OnlineSearchCache(int maxEntries = 200, int ttlSeconds = 300)
    {
        _maxEntries = Math.Max(1, maxEntries);
        _ttl = TimeSpan.FromSeconds(Math.Max(1, ttlSeconds));
    }

    public bool TryGet(string key, out OnlineSearchPage? page)
    {
        lock (_gate)
        {
            page = null;
            if (!_map.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
            {
                return false;
            }

            if (node.Value.ExpiresAt <= DateTimeOffset.UtcNow || node.Value.Negative)
            {
                Remove(node);
                return false;
            }

            _order.Remove(node);
            _order.AddFirst(node);
            page = Clone(node.Value.Page!);
            return true;
        }
    }

    public bool IsNegative(string key)
    {
        lock (_gate)
        {
            if (!_map.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
            {
                return false;
            }

            if (node.Value.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                Remove(node);
                return false;
            }

            return node.Value.Negative;
        }
    }

    public void Put(string key, OnlineSearchPage page)
    {
        lock (_gate)
        {
            Add(new CacheEntry
            {
                Key = key,
                Page = Clone(page),
                ExpiresAt = DateTimeOffset.UtcNow.Add(_ttl)
            });
        }
    }

    public void MarkNegative(string key)
    {
        lock (_gate)
        {
            Add(new CacheEntry
            {
                Key = key,
                Negative = true,
                ExpiresAt = DateTimeOffset.UtcNow.Add(TimeSpan.FromSeconds(Math.Min(120d, _ttl.TotalSeconds)))
            });
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _order.Clear();
        }
    }

    internal int Count
    {
        get
        {
            lock (_gate)
            {
                return _map.Count;
            }
        }
    }

    private void Add(CacheEntry entry)
    {
        if (_map.TryGetValue(entry.Key, out LinkedListNode<CacheEntry>? existing))
        {
            Remove(existing);
        }

        LinkedListNode<CacheEntry> node = _order.AddFirst(entry);
        _map[entry.Key] = node;
        while (_order.Count > _maxEntries)
        {
            LinkedListNode<CacheEntry>? last = _order.Last;
            if (last == null)
            {
                break;
            }

            Remove(last);
        }
    }

    private void Remove(LinkedListNode<CacheEntry> node)
    {
        _order.Remove(node);
        _map.Remove(node.Value.Key);
    }

    private static OnlineSearchPage Clone(OnlineSearchPage page)
    {
        return new OnlineSearchPage
        {
            Keyword = page.Keyword,
            Page = page.Page,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
            HasMore = page.HasMore,
            Items = page.Items.ToList(),
            FilteredPaywallCount = page.FilteredPaywallCount,
            CachedAt = page.CachedAt
        };
    }

    private sealed class CacheEntry
    {
        public string Key { get; set; } = "";
        public OnlineSearchPage? Page { get; set; }
        public bool Negative { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
    }
}

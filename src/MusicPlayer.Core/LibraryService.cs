namespace MusicPlayer.Core;

public sealed class LibraryService : ILibraryService, IEphemeralTrackSink
{
    private readonly object _gate = new object();
    private readonly List<Track> _tracks = new List<Track>();
    private readonly Dictionary<string, Track> _byId = new Dictionary<string, Track>(StringComparer.OrdinalIgnoreCase);
    private readonly AppLogger _logger;

    public LibraryService()
        : this(null, null)
    {
    }

    public LibraryService(IEnumerable<Track>? initialTracks)
        : this(initialTracks, null)
    {
    }

    public LibraryService(IEnumerable<Track>? initialTracks, AppLogger? logger)
    {
        _logger = logger ?? new AppLogger();
        if (initialTracks != null)
        {
            Replace(initialTracks);
        }
    }

    public event EventHandler<LibraryChangedEventArgs>? Changed;

    public IReadOnlyList<Track> Tracks
    {
        get
        {
            lock (_gate)
            {
                return _tracks.ToArray();
            }
        }
    }

    public Task<ImportResult> ImportPathsAsync(
        IEnumerable<string> paths,
        IProgress<ImportProgress> progress,
        CancellationToken ct)
    {
        var coordinator = new ImportCoordinator(this, _logger);
        return coordinator.ImportAsync(paths, progress, ct);
    }

    public void Replace(IEnumerable<Track> tracks)
    {
        string[] ids;
        lock (_gate)
        {
            _tracks.Clear();
            _byId.Clear();
            if (tracks != null)
            {
                foreach (Track track in tracks)
                {
                    if (track == null)
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(track.Id))
                    {
                        track.Id = PathIdentity.ComputeId(track.Path);
                    }

                    if (_byId.ContainsKey(track.Id))
                    {
                        continue;
                    }

                    _tracks.Add(track);
                    _byId[track.Id] = track;
                }
            }

            ids = _tracks.Select(track => track.Id).ToArray();
        }

        Changed?.Invoke(this, new LibraryChangedEventArgs(ChangeKind.Replaced, ids));
    }

    public bool Remove(string trackId)
    {
        if (string.IsNullOrEmpty(trackId))
        {
            return false;
        }

        lock (_gate)
        {
            if (!_byId.TryGetValue(trackId, out Track? track))
            {
                return false;
            }

            _tracks.Remove(track);
            _byId.Remove(trackId);
        }

        Changed?.Invoke(this, new LibraryChangedEventArgs(ChangeKind.Removed, new[] { trackId }));
        return true;
    }

    /// <summary>
    /// Mark library entries whose file no longer exists as Missing. Call on startup and
    /// before showing the "remove missing" action so the UI filter has current data.
    /// </summary>
    public int RefreshMissing()
    {
        string[] updated;
        lock (_gate)
        {
            updated = _tracks
                .Where(track => !string.IsNullOrWhiteSpace(track.Path)
                    && track.Status != TrackStatus.Missing
                    && !IsOnUnreadyDrive(track.Path)
                    && !File.Exists(track.Path))
                .Select(track => track.Id)
                .ToArray();

            if (updated.Length == 0)
            {
                return 0;
            }

            var set = new HashSet<string>(updated, StringComparer.OrdinalIgnoreCase);
            foreach (Track track in _tracks)
            {
                if (!set.Contains(track.Id))
                {
                    continue;
                }

                track.Status = TrackStatus.Missing;
                track.StatusMessage = "文件不存在或已被移动，可从列表移除。";
            }
        }

        Changed?.Invoke(this, new LibraryChangedEventArgs(ChangeKind.Updated, updated));
        return updated.Length;
    }

    public int RemoveMissing()
    {
        string[] removed;
        lock (_gate)
        {
            removed = _tracks
                .Where(track => !string.IsNullOrWhiteSpace(track.Path)
                    && !IsOnUnreadyDrive(track.Path)
                    && (track.Status == TrackStatus.Missing || !File.Exists(track.Path)))
                .Select(track => track.Id)
                .ToArray();
            if (removed.Length == 0)
            {
                return 0;
            }

            var set = new HashSet<string>(removed, StringComparer.OrdinalIgnoreCase);
            _tracks.RemoveAll(track => set.Contains(track.Id));
            foreach (string id in removed)
            {
                _byId.Remove(id);
            }
        }

        Changed?.Invoke(this, new LibraryChangedEventArgs(ChangeKind.Removed, removed));
        return removed.Length;
    }

    /// <summary>
    /// A removable drive that is not plugged in must not make its tracks look missing.
    /// </summary>
    private static bool IsOnUnreadyDrive(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string? root;
        try
        {
            root = Path.GetPathRoot(path);
        }
        catch (Exception)
        {
            return false;
        }

        if (string.IsNullOrEmpty(root))
        {
            return false;
        }

        try
        {
            return !new DriveInfo(root).IsReady;
        }
        catch (Exception)
        {
            // Unknown root: fall back to the normal file check.
            return false;
        }
    }

    public void SetFavorite(string trackId, bool value)
    {
        lock (_gate)
        {
            if (!_byId.TryGetValue(trackId, out Track? track))
            {
                return;
            }

            track.IsFavorite = value;
        }

        Changed?.Invoke(this, new LibraryChangedEventArgs(ChangeKind.Updated, new[] { trackId }));
    }

    public IReadOnlyList<Track> Search(string keyword, bool favoritesOnly)
    {
        return SearchService.Query(Tracks, keyword, favoritesOnly);
    }

    public void AddEphemeral(Track track)
    {
        if (track == null || string.IsNullOrEmpty(track.Id))
        {
            return;
        }

        lock (_gate)
        {
            if (_byId.ContainsKey(track.Id))
            {
                return;
            }

            track.IsEphemeral = true;
            _tracks.Add(track);
            _byId[track.Id] = track;
        }

        Changed?.Invoke(this, new LibraryChangedEventArgs(ChangeKind.Added, new[] { track.Id }));
    }

    public void RemoveEphemeral(string trackId)
    {
        if (string.IsNullOrEmpty(trackId))
        {
            return;
        }

        lock (_gate)
        {
            if (!_byId.TryGetValue(trackId, out Track? track) || !track.IsEphemeral)
            {
                return;
            }

            _tracks.Remove(track);
            _byId.Remove(trackId);
        }

        Changed?.Invoke(this, new LibraryChangedEventArgs(ChangeKind.Removed, new[] { trackId }));
    }
}

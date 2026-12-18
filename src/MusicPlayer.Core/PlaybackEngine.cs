using System.Timers;
using NAudio.Vorbis;
using NAudio.Wave;

namespace MusicPlayer.Core;

/// <summary>
/// NAudio backed playback engine. Core has no WPF dependency; the UI subscribes to events.
/// </summary>
public sealed class PlaybackEngine : IPlaybackEngine
{
    private readonly ILibraryService _library;
    private readonly IQueueService _queue;
    private readonly AppLogger _logger;
    private readonly object _gate = new object();
    private readonly System.Timers.Timer _statusTimer;

    private IWavePlayer? _output;
    private WaveStream? _reader;
    private string? _currentId;
    private TimeSpan _duration;
    private float _volume = 0.8f;
    private bool _muted;
    private PlayMode _mode = PlayMode.Sequential;
    private PlaybackState _state = PlaybackState.Stopped;
    private bool _disposed;
    private bool _restoredWithoutOutput;

    // Test-visible diagnostics; the public API stays limited to the frozen contract.
    internal bool HasPreparedDecoderWithoutOutput
    {
        get
        {
            lock (_gate)
            {
                return _restoredWithoutOutput && _output == null && _reader != null;
            }
        }
    }

    internal bool IsOutputStarted
    {
        get
        {
            lock (_gate)
            {
                return _output != null;
            }
        }
    }

    internal int PreparedDecoderReuseCount { get; private set; }

    internal TimeSpan LastReusedStartAt { get; private set; }

    public PlaybackEngine(ILibraryService library, IQueueService queue)
        : this(library, queue, null)
    {
    }

    public PlaybackEngine(ILibraryService library, IQueueService queue, AppLogger? logger)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _logger = logger ?? new AppLogger();
        _statusTimer = new System.Timers.Timer(300d)
        {
            AutoReset = true,
            Enabled = false
        };
        _statusTimer.Elapsed += OnStatusTimerElapsed;
    }

    public event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;
    public event EventHandler<PlaybackErrorEventArgs>? Error;

    public PlaybackSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return new PlaybackSnapshot
                {
                    State = _state,
                    CurrentTrackId = _currentId,
                    Position = CurrentPositionUnsafe(),
                    Duration = _duration,
                    Volume = _volume,
                    Muted = _muted,
                    Mode = _mode
                };
            }
        }
    }

    public Task PlayAsync(string trackId, TimeSpan startAt)
    {
        ThrowIfDisposed();
        Track? track = FindTrack(trackId);
        if (track == null)
        {
            RaiseError(trackId, "未找到该曲目。", "TRACK_NOT_FOUND");
            return Task.CompletedTask;
        }

        AudioFormatKind kind = FormatSniffer.Detect(track.Path);
        if (!IsUsable(track, kind))
        {
            RaiseError(track.Id, "文件不可播放或已被移除。", "FILE_UNAVAILABLE");
            return Task.CompletedTask;
        }

        try
        {
            WaveStream? prepared = null;
            lock (_gate)
            {
                if (_restoredWithoutOutput
                    && _reader != null
                    && PathIdentity.SameId(_currentId, track.Id))
                {
                    prepared = _reader;
                }
            }

            if (prepared != null)
            {
                // A previous Restore already opened the decoder. Re-seek and start
                // the output; never decode the same file twice.
                TimeSpan reuseTarget = ClampStartAt(startAt, prepared.TotalTime);
                prepared.CurrentTime = reuseTarget;
                LastReusedStartAt = reuseTarget;
                PreparedDecoderReuseCount++;
                lock (_gate)
                {
                    _restoredWithoutOutput = false;
                    _duration = prepared.TotalTime;
                }

                StartOutput(prepared, track.Id);
            }
            else
            {
                StopCurrent();
                WaveStream reader = CreateReader(track.Path, kind);
                reader.CurrentTime = ClampStartAt(startAt, reader.TotalTime);
                lock (_gate)
                {
                    _reader = reader;
                    _currentId = track.Id;
                    _duration = reader.TotalTime;
                    _restoredWithoutOutput = false;
                }

                StartOutput(reader, track.Id);
            }

            RaiseStateChanged();
        }
        catch (Exception ex)
        {
            _logger.Error("playback start failed: " + ex.GetType().Name);
            StopCurrent();
            lock (_gate)
            {
                _state = PlaybackState.Stopped;
            }

            RaiseError(track.Id, "音频设备初始化失败或文件解码失败。", "PLAYBACK_START");
            RaiseStateChanged();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Prepare a paused, pre-decoded track for silent resume at startup.
    /// The audio output is deliberately not created or started.
    /// </summary>
    public void Restore(string trackId, TimeSpan position)
    {
        ThrowIfDisposed();
        Track? track = FindTrack(trackId);
        if (track == null)
        {
            StopPlayback();
            RaiseError(trackId, "未找到该曲目，无法恢复播放位置。", "TRACK_NOT_FOUND");
            return;
        }

        AudioFormatKind kind = FormatSniffer.Detect(track.Path);
        if (!IsUsable(track, kind))
        {
            StopPlayback();
            RaiseError(track.Id, "文件不可播放或已被移除，无法恢复播放位置。", "FILE_UNAVAILABLE");
            return;
        }

        try
        {
            StopCurrent();
            WaveStream reader = CreateReader(track.Path, kind);
            reader.CurrentTime = ClampStartAt(position, reader.TotalTime);
            lock (_gate)
            {
                _reader = reader;
                _output = null;
                _currentId = track.Id;
                _duration = reader.TotalTime;
                _state = PlaybackState.Paused;
                _restoredWithoutOutput = true;
            }
        }
        catch (Exception ex)
        {
            _logger.Error("restore failed: " + ex.GetType().Name);
            StopCurrent();
            lock (_gate)
            {
                _currentId = null;
                _state = PlaybackState.Stopped;
            }

            RaiseError(track.Id, "恢复播放位置失败。", "RESTORE");
            RaiseStateChanged();
            return;
        }

        RaiseStateChanged();
    }

    public void Pause()
    {
        ThrowIfDisposed();
        IWavePlayer? output;
        lock (_gate)
        {
            output = _output;
            if (output == null || _state != PlaybackState.Playing)
            {
                return;
            }
        }

        try
        {
            output.Pause();
        }
        catch (Exception ex)
        {
            _logger.Warn("pause failed: " + ex.GetType().Name);
            RaiseError(_currentId ?? string.Empty, "暂停播放失败。", "PAUSE");
            return;
        }

        lock (_gate)
        {
            _state = PlaybackState.Paused;
        }

        RaiseStateChanged();
    }

    public void Resume()
    {
        ThrowIfDisposed();
        IWavePlayer? output;
        lock (_gate)
        {
            output = _output;
            if (output == null || _state != PlaybackState.Paused)
            {
                return;
            }
        }

        try
        {
            output.Play();
        }
        catch (Exception ex)
        {
            _logger.Warn("resume failed: " + ex.GetType().Name);
            RaiseError(_currentId ?? string.Empty, "继续播放失败。", "RESUME");
            return;
        }

        lock (_gate)
        {
            _state = PlaybackState.Playing;
        }

        RaiseStateChanged();
    }

    public void Seek(TimeSpan position)
    {
        ThrowIfDisposed();
        WaveStream? reader;
        TimeSpan total;
        lock (_gate)
        {
            reader = _reader;
            total = _duration;
        }

        if (reader == null)
        {
            return;
        }

        TimeSpan target = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        if (target > total)
        {
            target = total;
        }

        try
        {
            reader.CurrentTime = target;
        }
        catch (Exception ex)
        {
            _logger.Warn("seek failed: " + ex.GetType().Name);
            RaiseError(_currentId ?? string.Empty, "定位播放位置失败。", "SEEK");
            return;
        }

        RaiseStateChanged();
    }

    public void SetVolume(float volume01)
    {
        ThrowIfDisposed();
        float value = float.IsNaN(volume01) ? 0f : Math.Clamp(volume01, 0f, 1f);
        IWavePlayer? output;
        lock (_gate)
        {
            _volume = value;
            output = _output;
        }

        try
        {
            if (output != null)
            {
                output.Volume = _muted ? 0f : value;
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("volume update failed: " + ex.GetType().Name);
        }

        RaiseStateChanged();
    }

    public void SetMuted(bool muted)
    {
        ThrowIfDisposed();
        IWavePlayer? output;
        lock (_gate)
        {
            _muted = muted;
            output = _output;
        }

        try
        {
            if (output != null)
            {
                output.Volume = muted ? 0f : _volume;
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("mute update failed: " + ex.GetType().Name);
        }

        RaiseStateChanged();
    }

    public void SetMode(PlayMode mode)
    {
        ThrowIfDisposed();
        lock (_gate)
        {
            _mode = mode;
        }

        RaiseStateChanged();
    }

    public void Next()
    {
        ThrowIfDisposed();
        string? current;
        PlayMode mode;
        lock (_gate)
        {
            current = _currentId;
            mode = _mode;
        }

        string? next = PlayModeController.ResolveNext(
            _queue.TrackIds,
            current,
            mode,
            userTriggered: true,
            isPlayable: IsPlayable);

        if (next == null)
        {
            StopPlayback();
            return;
        }

        _ = PlayAsync(next, TimeSpan.Zero);
    }

    public void Previous()
    {
        ThrowIfDisposed();
        string? current;
        PlayMode mode;
        lock (_gate)
        {
            current = _currentId;
            mode = _mode;
        }

        string? previous = PlayModeController.ResolvePrevious(
            _queue.TrackIds,
            current,
            mode,
            isPlayable: IsPlayable);

        if (previous == null)
        {
            Seek(TimeSpan.Zero);
            return;
        }

        _ = PlayAsync(previous, TimeSpan.Zero);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _statusTimer.Elapsed -= OnStatusTimerElapsed;
        _statusTimer.Stop();
        _statusTimer.Dispose();
        StopCurrent();
        lock (_gate)
        {
            _disposed = true;
            _state = PlaybackState.Stopped;
        }
    }

    private static bool IsUsable(Track track, AudioFormatKind kind)
    {
        return kind != AudioFormatKind.Unsupported
            && track.Status != TrackStatus.Unsupported
            && track.Status != TrackStatus.Unreadable
            && track.Status != TrackStatus.Missing
            && !string.IsNullOrWhiteSpace(track.Path)
            && File.Exists(track.Path);
    }

    private static TimeSpan ClampStartAt(TimeSpan startAt, TimeSpan total)
    {
        if (startAt <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return startAt < total ? startAt : total;
    }

    private void StartOutput(WaveStream reader, string trackId)
    {
        float volume;
        bool muted;
        lock (_gate)
        {
            volume = _volume;
            muted = _muted;
        }

        var output = new WaveOutEvent
        {
            DeviceNumber = -1
        };
        output.PlaybackStopped += OnPlaybackStopped;
        output.Init(reader);
        output.Volume = muted ? 0f : volume;

        lock (_gate)
        {
            _output = output;
            _currentId = trackId;
            _duration = reader.TotalTime;
            _state = PlaybackState.Playing;
        }

        output.Play();
        _statusTimer.Start();
    }

    private static WaveStream CreateReader(string path, AudioFormatKind kind)
    {
        switch (kind)
        {
            case AudioFormatKind.Wav:
                return new WaveFileReader(path);
            case AudioFormatKind.Mp3:
                return new AudioFileReader(path);
            case AudioFormatKind.Flac:
            case AudioFormatKind.M4A:
            case AudioFormatKind.Mp4:
            case AudioFormatKind.Aac:
                return new MediaFoundationReader(path);
            case AudioFormatKind.OggVorbis:
                return new VorbisWaveReader(path);
            default:
                throw new NotSupportedException("format not supported");
        }
    }

    private Track? FindTrack(string id)
    {
        foreach (Track track in _library.Tracks)
        {
            if (PathIdentity.SameId(track.Id, id))
            {
                return track;
            }
        }

        return null;
    }

    private bool IsPlayable(string id)
    {
        Track? track = FindTrack(id);
        return track != null
            && track.Status == TrackStatus.Ready
            && File.Exists(track.Path);
    }

    private void StopCurrent()
    {
        _statusTimer.Stop();
        IWavePlayer? output;
        WaveStream? reader;
        lock (_gate)
        {
            output = _output;
            reader = _reader;
            _output = null;
            _reader = null;
            _duration = TimeSpan.Zero;
            _restoredWithoutOutput = false;
        }

        if (output != null)
        {
            output.PlaybackStopped -= OnPlaybackStopped;
            try
            {
                output.Stop();
            }
            catch (Exception ex)
            {
                _logger.Warn("output stop failed: " + ex.GetType().Name);
            }

            try
            {
                output.Dispose();
            }
            catch (Exception ex)
            {
                _logger.Warn("output dispose failed: " + ex.GetType().Name);
            }
        }

        if (reader != null)
        {
            try
            {
                reader.Dispose();
            }
            catch (Exception ex)
            {
                _logger.Warn("reader dispose failed: " + ex.GetType().Name);
            }
        }
    }

    private void StopPlayback()
    {
        StopCurrent();
        lock (_gate)
        {
            _currentId = null;
            _state = PlaybackState.Stopped;
        }

        RaiseStateChanged();
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.Exception != null)
        {
            _logger.Warn("playback stopped with error: " + e.Exception.GetType().Name);
            RaiseError(_currentId ?? string.Empty, "播放过程中发生解码错误。", "DECODE");
        }

        // Natural end advances according to the active play mode. Run off the
        // audio callback thread so decoder setup never blocks the output thread.
        _ = Task.Run(() =>
        {
            try
            {
                Next();
            }
            catch (Exception ex)
            {
                _logger.Warn("next after end failed: " + ex.GetType().Name);
            }
        });
    }

    private void OnStatusTimerElapsed(object? sender, ElapsedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        PlaybackState state;
        lock (_gate)
        {
            state = _state;
        }

        if (state == PlaybackState.Playing)
        {
            RaiseStateChanged();
        }
    }

    private TimeSpan CurrentPositionUnsafe()
    {
        try
        {
            return _reader?.CurrentTime ?? TimeSpan.Zero;
        }
        catch (Exception)
        {
            return TimeSpan.Zero;
        }
    }

    private void RaiseStateChanged()
    {
        PlaybackStateChangedEventArgs args;
        lock (_gate)
        {
            args = new PlaybackStateChangedEventArgs(
                _state,
                _currentId,
                CurrentPositionUnsafe(),
                _duration,
                _volume,
                _muted,
                _mode);
        }

        StateChanged?.Invoke(this, args);
    }

    private void RaiseError(string trackId, string message, string code)
    {
        Error?.Invoke(this, new PlaybackErrorEventArgs(trackId, message, code));
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(PlaybackEngine));
        }
    }
}

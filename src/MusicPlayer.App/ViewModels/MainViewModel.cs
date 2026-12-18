using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using MusicPlayer.Core;

namespace MusicPlayer.App.ViewModels
{
    public sealed class MainViewModel : INotifyPropertyChanged
    {
        private readonly ILibraryService _library;
        private readonly IQueueService _queue;
        private readonly IPlaybackEngine _playback;
        private readonly Action _saveState;
        private readonly Action<string> _showError;
        private readonly Action<string> _showInfo;
        private readonly Dispatcher _dispatcher;

        private readonly ObservableCollection<TrackViewModel> _visibleTracks;
        private readonly ObservableCollection<QueueItemViewModel> _queueItems;

        private string _searchText = string.Empty;
        private bool _favoritesOnly;
        private string _currentTitle = "未在播放";
        private string _currentArtist = string.Empty;
        private TimeSpan _position;
        private TimeSpan _duration;
        private double _volumePercent = 100;
        private bool _isMuted;
        private PlayMode _mode = PlayMode.Sequential;
        private string _modeText = "顺序";
        private string _playButtonText = "播放";
        private bool _isImporting;
        private string _importProgressText = string.Empty;
        private TrackViewModel _currentTrack;
        private bool _isSeekDragging;
        private IReadOnlyList<LyricLine> _lyricLines = Array.Empty<LyricLine>();
        private int _currentLyricIndex = -1;
        private string _lrcPath = string.Empty;
        private DispatcherTimer _sleepTimer;
        private TimeSpan _sleepRemaining;
        private int _sleepMinutes;

        public MainViewModel(
            ILibraryService library,
            IQueueService queue,
            IPlaybackEngine playback,
            Action saveState,
            Action<string> showError,
            Action<string> showInfo,
            bool favoritesOnly)
        {
            _library = library;
            _queue = queue;
            _playback = playback;
            _saveState = saveState;
            _showError = showError;
            _showInfo = showInfo;
            _favoritesOnly = favoritesOnly;
            _dispatcher = Dispatcher.CurrentDispatcher;

            _visibleTracks = new ObservableCollection<TrackViewModel>();
            _queueItems = new ObservableCollection<QueueItemViewModel>();

            _library.Changed += Library_Changed;
            _queue.QueueChanged += Queue_QueueChanged;
            _playback.StateChanged += Playback_StateChanged;
            _playback.Error += Playback_Error;

            RefreshVisibleTracks();
            RefreshQueue();
            InitializeFromSnapshot();
        }

        public ObservableCollection<TrackViewModel> VisibleTracks { get { return _visibleTracks; } }
        public ObservableCollection<QueueItemViewModel> QueueItems { get { return _queueItems; } }

        // Search text is set by the debounce timer in the view; setting it alone does not re-query.
        public string SearchText
        {
            get { return _searchText; }
            set { _searchText = value ?? string.Empty; }
        }

        public bool FavoritesOnly
        {
            get { return _favoritesOnly; }
            set { _favoritesOnly = value; }
        }

        // Lyrics: loaded from a .lrc file next to the current track.
        public IReadOnlyList<LyricLine> LyricLines
        {
            get { return _lyricLines; }
            private set { _lyricLines = value ?? Array.Empty<LyricLine>(); OnPropertyChanged(); }
        }

        public int CurrentLyricIndex
        {
            get { return _currentLyricIndex; }
            private set { if (_currentLyricIndex == value) return; _currentLyricIndex = value; OnPropertyChanged(); }
        }

        public string LrcPath
        {
            get { return _lrcPath; }
            private set { _lrcPath = value ?? string.Empty; OnPropertyChanged(); }
        }

        public TimeSpan SleepTimerRemaining
        {
            get { return _sleepRemaining; }
            private set { _sleepRemaining = value; OnPropertyChanged(); OnPropertyChanged(nameof(SleepTimerText)); }
        }

        public int SleepMinutes
        {
            get { return _sleepMinutes; }
            private set { _sleepMinutes = value; OnPropertyChanged(); }
        }

        public string SleepTimerText
        {
            get
            {
                if (_sleepMinutes <= 0) return "定时关闭";
                int total = (int)Math.Ceiling(_sleepRemaining.TotalMinutes);
                return "定时 " + total + " 分钟";
            }
        }

        public void SetSleepTimer(int minutes)
        {
            CancelSleepTimer();
            if (minutes <= 0) return;
            SleepMinutes = minutes;
            SleepTimerRemaining = TimeSpan.FromMinutes(minutes);
            _sleepTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _sleepTimer.Tick += SleepTimer_Tick;
            _sleepTimer.Start();
        }

        public void CancelSleepTimer()
        {
            if (_sleepTimer != null)
            {
                _sleepTimer.Stop();
                _sleepTimer.Tick -= SleepTimer_Tick;
                _sleepTimer = null;
            }
            SleepMinutes = 0;
            SleepTimerRemaining = TimeSpan.Zero;
        }

        private void SleepTimer_Tick(object sender, EventArgs e)
        {
            SleepTimerRemaining = _sleepRemaining > TimeSpan.Zero
                ? _sleepRemaining - TimeSpan.FromSeconds(1) : TimeSpan.Zero;
            if (_sleepRemaining <= TimeSpan.Zero)
            {
                CancelSleepTimer();
                try { _playback.Pause(); } catch (Exception ex) { Report(ex); }
                _showInfo?.Invoke("定时关闭已到，播放已暂停。");
            }
        }

        public string CurrentTitle
        {
            get { return _currentTitle; }
            private set { if (_currentTitle == value) return; _currentTitle = value; OnPropertyChanged(); }
        }

        public string CurrentArtist
        {
            get { return _currentArtist; }
            private set { if (_currentArtist == value) return; _currentArtist = value; OnPropertyChanged(); }
        }

        public TimeSpan Position
        {
            get { return _position; }
            private set
            {
                if (_position == value) return;
                _position = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PositionText));
                OnPropertyChanged(nameof(PositionSeconds));
                if (_lyricLines.Count > 0)
                    CurrentLyricIndex = LyricsParser.IndexAt(_lyricLines, _position);
            }
        }

        public TimeSpan Duration
        {
            get { return _duration; }
            private set
            {
                if (_duration == value) return;
                _duration = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DurationText));
                OnPropertyChanged(nameof(DurationSeconds));
            }
        }

        public string PositionText { get { return FormatTime(Position); } }
        public string DurationText { get { return FormatTime(Duration); } }
        public double PositionSeconds { get { return Math.Max(0d, Position.TotalSeconds); } }
        public double DurationSeconds { get { return Math.Max(0d, Duration.TotalSeconds); } }

        // Slider binds two-way; the setter drives the engine directly.
        public double VolumePercent
        {
            get { return _volumePercent; }
            set
            {
                double v = Math.Max(0d, Math.Min(100d, double.IsNaN(value) ? 0d : value));
                if (Math.Abs(_volumePercent - v) < 0.5d) return;
                _volumePercent = v;
                OnPropertyChanged();
                try { _playback.SetVolume((float)(v / 100d)); }
                catch (Exception ex) { Report(ex); }
            }
        }

        public bool IsMuted
        {
            get { return _isMuted; }
            set
            {
                if (_isMuted == value) return;
                _isMuted = value;
                OnPropertyChanged();
                try { _playback.SetMuted(value); }
                catch (Exception ex) { Report(ex); }
            }
        }

        public string ModeText { get { return _modeText; } }
        public string PlayButtonText { get { return _playButtonText; } }

        // True while audio is playing; drives the rotating vinyl on the Now Playing page.
        public bool IsPlaying
        {
            get { return _playButtonText == "暂停"; }
        }

        public bool IsImporting
        {
            get { return _isImporting; }
            private set { if (_isImporting == value) return; _isImporting = value; OnPropertyChanged(); }
        }

        public string ImportProgressText
        {
            get { return _importProgressText; }
            private set { if (_importProgressText == value) return; _importProgressText = value; OnPropertyChanged(); }
        }

        // Set by the view while the user drags the seek slider, so state events do not fight the drag.
        public bool IsSeekDragging
        {
            get { return _isSeekDragging; }
            set { _isSeekDragging = value; }
        }

        // ---------- Core event handlers ----------

        private void Library_Changed(object sender, LibraryChangedEventArgs e)
        {
            RunOnUi(() => { RefreshVisibleTracks(); RefreshQueue(); });
        }

        private void Queue_QueueChanged(object sender, EventArgs e)
        {
            RunOnUi(RefreshQueue);
        }

        private void Playback_StateChanged(object sender, PlaybackStateChangedEventArgs e)
        {
            RunOnUi(() =>
            {
                if (!_isSeekDragging) Position = e.Position;
                Duration = e.Duration;

                double vol = Math.Round((double)e.Volume * 100d);
                if (Math.Abs(_volumePercent - vol) > 0.5d)
                {
                    _volumePercent = vol;
                    OnPropertyChanged(nameof(VolumePercent));
                }
                if (_isMuted != e.Muted)
                {
                    _isMuted = e.Muted;
                    OnPropertyChanged(nameof(IsMuted));
                }
                if (_mode != e.Mode)
                {
                    _mode = e.Mode;
                    _modeText = ModeToText(e.Mode);
                    OnPropertyChanged(nameof(ModeText));
                }

                string buttonText = Convert.ToString(e.State) == "Playing" ? "暂停" : "播放";
                if (_playButtonText != buttonText)
                {
                    _playButtonText = buttonText;
                    OnPropertyChanged(nameof(PlayButtonText));
                    OnPropertyChanged(nameof(IsPlaying));
                }

                if (!string.IsNullOrEmpty(e.CurrentTrackId))
                    SetCurrentTrack(e.CurrentTrackId);
            });
        }

        private void Playback_Error(object sender, PlaybackErrorEventArgs e)
        {
            RunOnUi(() =>
            {
                string message = string.IsNullOrWhiteSpace(e.Message) ? "曲目无法播放，请检查文件。" : e.Message;
                _showError?.Invoke("播放失败：" + message);
            });
        }

        private void InitializeFromSnapshot()
        {
            try
            {
                PlaybackSnapshot snapshot = _playback.Snapshot;
                _volumePercent = Math.Round((double)snapshot.Volume * 100d);
                _isMuted = snapshot.Muted;
                _mode = snapshot.Mode;
                _modeText = ModeToText(snapshot.Mode);
                OnPropertyChanged(nameof(VolumePercent));
                OnPropertyChanged(nameof(IsMuted));
                OnPropertyChanged(nameof(ModeText));

                // F5: the restore events fire before this VM exists, so read position/duration
                // from the live snapshot directly; otherwise the seek bar would show 0:00.
                Position = snapshot.Position;
                Duration = snapshot.Duration;
                _playButtonText = Convert.ToString(snapshot.State) == "Playing" ? "暂停" : "播放";
                OnPropertyChanged(nameof(PlayButtonText));
                OnPropertyChanged(nameof(IsPlaying));

                if (!string.IsNullOrEmpty(snapshot.CurrentTrackId))
                    SetCurrentTrack(snapshot.CurrentTrackId);
            }
            catch (Exception)
            {
                // Keep defaults if the engine has no snapshot yet.
            }
        }

        private void SetCurrentTrack(string trackId)
        {
            TrackViewModel found = _visibleTracks.FirstOrDefault(t => t.Id == trackId);
            if (found == null)
            {
                Track model = _library.Tracks.FirstOrDefault(t => t.Id == trackId);
                if (model != null) found = new TrackViewModel(model);
            }
            if (found == _currentTrack) return;

            if (_currentTrack != null) _currentTrack.IsCurrent = false;
            _currentTrack = found;
            if (found != null) found.IsCurrent = true;

            CurrentTitle = found == null ? "未在播放" : found.Title;
            CurrentArtist = found == null ? string.Empty : found.Artist;
            LoadLyrics(found);
        }

        private void LoadLyrics(TrackViewModel track)
        {
            LyricLines = Array.Empty<LyricLine>();
            CurrentLyricIndex = -1;
            LrcPath = string.Empty;
            if (track == null) return;
            Track model = _library.Tracks.FirstOrDefault(t => t.Id == track.Id);
            if (model == null || string.IsNullOrWhiteSpace(model.Path)) return;
            try
            {
                string lrc = Path.ChangeExtension(model.Path, ".lrc");
                if (!File.Exists(lrc)) return;
                LrcPath = lrc;
                LyricLines = LyricsParser.Parse(File.ReadAllText(lrc));
                CurrentLyricIndex = LyricsParser.IndexAt(LyricLines, _position);
            }
            catch (Exception) { /* lyrics are optional; never break playback */ }
        }

        private void RunOnUi(Action action)
        {
            if (_dispatcher.CheckAccess()) action();
            else _dispatcher.BeginInvoke(action);
        }

        // ---------- List / queue refresh ----------

        public void RefreshVisibleTracks()
        {
            RunOnUi(() =>
            {
                IReadOnlyList<Track> raw;
                try
                {
                    raw = _library.Search(_searchText, _favoritesOnly) ?? new List<Track>();
                }
                catch (Exception ex) { Report(ex); return; }

                List<Track> tracks = raw.Where(t => t != null && !string.IsNullOrEmpty(t.Id))
                    .GroupBy(t => t.Id).Select(g => g.First()).ToList();
                HashSet<string> keep = new HashSet<string>(tracks.Select(t => t.Id));

                for (int i = _visibleTracks.Count - 1; i >= 0; i--)
                    if (!keep.Contains(_visibleTracks[i].Id)) _visibleTracks.RemoveAt(i);

                Dictionary<string, TrackViewModel> existing = _visibleTracks.ToDictionary(t => t.Id);
                foreach (Track track in tracks)
                {
                    TrackViewModel vm;
                    if (existing.TryGetValue(track.Id, out vm)) vm.Refresh(track);
                    else _visibleTracks.Add(new TrackViewModel(track));
                }
            });
        }

        public void RefreshQueue()
        {
            RunOnUi(() =>
            {
                List<string> ids = _queue.TrackIds == null ? new List<string>() : _queue.TrackIds.ToList();
                _queueItems.Clear();
                foreach (string id in ids)
                {
                    Track track = _library.Tracks.FirstOrDefault(t => t.Id == id);
                    string title = track == null
                        ? "（曲目已不存在）"
                        : (string.IsNullOrWhiteSpace(track.Title) ? track.FileName : track.Title);
                    _queueItems.Add(new QueueItemViewModel(id, _queueItems.Count + 1, title));
                }
            });
        }

        // ---------- Playback commands ----------

        public void PlayTrack(TrackViewModel track)
        {
            if (track == null) return;
            try
            {
                if (!track.IsAvailable)
                {
                    _showError?.Invoke("该曲目不可用：" + track.StatusText);
                    return;
                }
                _ = _playback.PlayAsync(track.Id, TimeSpan.Zero);
            }
            catch (Exception ex) { Report(ex); }
        }

        public void PlayQueueAt(int index)
        {
            try
            {
                IReadOnlyList<string> ids = _queue.TrackIds;
                if (ids == null || index < 0 || index >= ids.Count) return;
                _ = _playback.PlayAsync(ids[index], TimeSpan.Zero);
            }
            catch (Exception ex) { Report(ex); }
        }

        public void TogglePlayPause()
        {
            try
            {
                PlaybackSnapshot snapshot = _playback.Snapshot;
                string state = Convert.ToString(snapshot.State);
                if (state == "Playing") { _playback.Pause(); return; }
                if (state == "Paused") { _playback.Resume(); return; }

                string id = snapshot.CurrentTrackId;
                if (string.IsNullOrEmpty(id) && _queue.TrackIds != null && _queue.TrackIds.Count > 0)
                    id = _queue.TrackIds[0];
                if (string.IsNullOrEmpty(id))
                {
                    TrackViewModel first = _visibleTracks.FirstOrDefault(t => t.IsAvailable);
                    id = first == null ? null : first.Id;
                }
                if (string.IsNullOrEmpty(id))
                {
                    _showInfo?.Invoke("请先导入歌曲，再开始播放。");
                    return;
                }
                _ = _playback.PlayAsync(id, TimeSpan.Zero);
            }
            catch (Exception ex) { Report(ex); }
        }

        public void Next() { SafeEngineCall(() => _playback.Next()); }
        public void Previous() { SafeEngineCall(() => _playback.Previous()); }

        public void Seek(double seconds)
        {
            try { _playback.Seek(TimeSpan.FromSeconds(Math.Max(0d, seconds))); }
            catch (Exception ex) { Report(ex); }
        }

        public void VolumeUp() { VolumePercent = Math.Min(100d, VolumePercent + 5d); }
        public void VolumeDown() { VolumePercent = Math.Max(0d, VolumePercent - 5d); }
        public void ToggleMute() { IsMuted = !IsMuted; }

        public void CycleMode()
        {
            try
            {
                PlayMode next;
                switch (_mode)
                {
                    case PlayMode.RepeatOne: next = PlayMode.RepeatAll; break;
                    case PlayMode.RepeatAll: next = PlayMode.Shuffle; break;
                    case PlayMode.Shuffle: next = PlayMode.Sequential; break;
                    default: next = PlayMode.RepeatOne; break;
                }
                _playback.SetMode(next);
                _mode = next;
                _modeText = ModeToText(next);
                OnPropertyChanged(nameof(ModeText));
                _saveState?.Invoke();
            }
            catch (Exception ex) { Report(ex); }
        }

        // ---------- Queue commands ----------

        public void EnqueueTrack(TrackViewModel track, bool playNext)
        {
            if (track == null) return;
            try
            {
                QueueInsertPosition position = playNext ? QueueInsertPosition.Next : QueueInsertPosition.End;
                _queue.Enqueue(new[] { track.Id }, position);
            }
            catch (Exception ex) { Report(ex); }
        }

        public void RemoveQueueAt(int index)
        {
            try
            {
                if (index < 0) return;
                if (!_queue.RemoveAt(index)) _showInfo?.Invoke("无法移除该队列项。");
            }
            catch (Exception ex) { Report(ex); }
        }

        public void MoveQueueItem(int fromIndex, int toIndex)
        {
            try
            {
                if (fromIndex < 0 || toIndex < 0 || fromIndex == toIndex) return;
                _queue.Move(fromIndex, toIndex);
            }
            catch (Exception ex) { Report(ex); }
        }

        public void ClearQueue()
        {
            try { _queue.Clear(); }
            catch (Exception ex) { Report(ex); }
        }

        // ---------- Library commands ----------

        public void ToggleFavorite(string trackId)
        {
            try
            {
                Track track = _library.Tracks.FirstOrDefault(t => t.Id == trackId);
                if (track == null) return;
                _library.SetFavorite(trackId, !track.IsFavorite);
                _saveState?.Invoke();
            }
            catch (Exception ex) { Report(ex); }
        }

        public void RemoveTrack(string trackId)
        {
            try
            {
                if (!_library.Remove(trackId)) _showInfo?.Invoke("移除失败，曲目可能已不存在。");
                _saveState?.Invoke();
            }
            catch (Exception ex) { Report(ex); }
        }

        public void RemoveMissing()
        {
            try
            {
                int removed = _library.RemoveMissing();
                _showInfo?.Invoke(removed > 0 ? "已移除 " + removed + " 个失效项。" : "没有需要移除的失效项。");
                _saveState?.Invoke();
            }
            catch (Exception ex) { Report(ex); }
        }

        public async Task ImportAsync(IEnumerable<string> paths, Action<ImportResult> onCompleted)
        {
            List<string> list = paths == null
                ? new List<string>()
                : paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            if (list.Count == 0) return;

            IsImporting = true;
            ImportProgressText = "正在准备导入…";
            try
            {
                Progress<ImportProgress> progress = new Progress<ImportProgress>(p => RunOnUi(() =>
                {
                    string current = string.IsNullOrWhiteSpace(p.CurrentPath)
                        ? string.Empty
                        : "：" + Path.GetFileName(p.CurrentPath);
                    ImportProgressText = "正在导入 " + p.Processed + "/" + p.Total + current + " …";
                }));

                ImportResult result = await _library.ImportPathsAsync(list, progress, CancellationToken.None);
                RefreshVisibleTracks();
                RefreshQueue();
                _saveState?.Invoke();
                onCompleted?.Invoke(result);
            }
            catch (Exception ex) { Report(ex); }
            finally
            {
                IsImporting = false;
                ImportProgressText = string.Empty;
            }
        }

        // ---------- Helpers ----------

        private void SafeEngineCall(Action action)
        {
            try { action(); }
            catch (Exception ex) { Report(ex); }
        }

        private void Report(Exception ex)
        {
            _showError?.Invoke("操作失败：" + FriendlyMessage(ex));
        }

        private static string FriendlyMessage(Exception ex)
        {
            if (ex is IOException) return "文件读写失败，请检查文件是否被占用或已损坏。";
            if (ex is UnauthorizedAccessException) return "没有访问权限，请检查文件所在位置。";
            if (ex is ArgumentException) return "参数无效，请重试。";
            return "操作未能完成，请稍后重试。";
        }

        private static string ModeToText(PlayMode mode)
        {
            switch (mode)
            {
                case PlayMode.RepeatOne: return "单曲循环";
                case PlayMode.RepeatAll: return "列表循环";
                case PlayMode.Shuffle: return "随机";
                default: return "顺序";
            }
        }

        private static string FormatTime(TimeSpan value)
        {
            if (value.TotalSeconds <= 0) return "0:00";
            int total = (int)Math.Round(value.TotalSeconds);
            return (total / 60).ToString() + ":" + (total % 60).ToString("00");
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

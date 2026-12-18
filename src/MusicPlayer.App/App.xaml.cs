using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MusicPlayer.App.ViewModels;
using MusicPlayer.Core;

namespace MusicPlayer.App
{
    public partial class App : Application
    {
        // Simple service locator; no MVVM framework.
        // Concrete type so startup can call LibraryService.RefreshMissing() (not on the interface).
        public static LibraryService Library { get; private set; }
        public static IQueueService Queue { get; private set; }
        public static IPlaybackEngine Playback { get; private set; }
        public static StateStore Store { get; private set; }

        // v2 pass-through services owned by Core.AppServices (lazy; no network/FFmpeg/plugin scan here).
        public static AppConfig Config { get { return AppServices.Config; } }
        public static IPluginManager PluginManager { get { return AppServices.PluginManager; } }
        public static IOnlinePlaybackService Online { get { return AppServices.Online; } }
        public static IDownloadService Downloads { get { return AppServices.Downloads; } }
        public static ITranscodeService Transcodes { get { return AppServices.Transcodes; } }
        public static IComplianceService Compliance { get { return AppServices.Compliance; } }
        public static IFFmpegRuntime Ffmpeg { get { return AppServices.Ffmpeg; } }

        // v3 pass-through services (lazy; no network/FFmpeg/plugin work on property access).
        public static IOnlineSearchService OnlineSearch { get { return AppServices.OnlineSearch; } }
        public static ICoverCache Covers { get { return AppServices.Covers; } }
        public static INetworkGateway Network { get { return AppServices.Network; } }

        private AppState _state;
        private MainWindow _mainWindow;

        protected override void OnStartup(StartupEventArgs e)
        {
            // Plugin host child process role: must run before any WPF initialization.
            if (e.Args != null && e.Args.Length > 0 &&
                string.Equals(e.Args[0], "--plugin-host", StringComparison.OrdinalIgnoreCase))
            {
                PluginHostRuntime.Run(e.Args);
                return;
            }

            base.OnStartup(e);

            // Apply the persisted theme before any window is constructed.
            try { ThemeManager.Apply(Config.Ui.ThemeMode); }
            catch (Exception) { /* theme is cosmetic; never block startup */ }

            DispatcherUnhandledException += App_DispatcherUnhandledException;

            string recoverMessage = null;
            try
            {
                AppBootstrap.Init();

                Store = new StateStore();
                _state = Store.Load() ?? new AppState();
                recoverMessage = Store.LastLoadMessage;

                Library = new LibraryService(_state.Library ?? new List<Track>());
                // F1: mark tracks whose files were deleted/moved since the last run as Missing.
                Library.RefreshMissing();
                Queue = new QueueService();
                Playback = new PlaybackEngine(Library, Queue);

                // Apply persisted playback settings before any UI is shown.
                Playback.SetVolume((float)Clamp01(_state.Volume));
                Playback.SetMuted(_state.Muted);
                Playback.SetMode(_state.PlayMode);

                if (_state.Queue != null && _state.Queue.Count > 0)
                    Queue.Enqueue(_state.Queue, QueueInsertPosition.End);

                bool favoritesOnly = _state.FavoritesOnlyFilter;
                _mainWindow = new MainWindow(new MainViewModel(
                    Library, Queue, Playback, SaveState, ShowError, ShowInfo, favoritesOnly));
                MainWindow = _mainWindow;
                _mainWindow.Closing += MainWindow_Closing;
            }
            catch (Exception ex)
            {
                SaveStateQuietly();
                WriteStartupDiagnostic(ex);
                ShowError(AppBrand.Name + " 初始化失败：" + FriendlyMessage(ex));
                Shutdown(1);
                return;
            }

            // Chinese load/recover prompt before the player window appears.
            if (!string.IsNullOrWhiteSpace(recoverMessage))
                ShowInfo(recoverMessage);

            _mainWindow.Show();

            // v3.1: register the shipped plug-ins from the install directory. Runs after
            // Show so startup stays fast; failures are logged and never block the UI.
            RegisterBuiltInPlugins();

            // F13/F5: defer resume until after Show so the VM exists and has subscribed
            // to StateChanged; the seek bar and play button then reflect the restored state.
            Dispatcher.BeginInvoke(new Action(RestorePlayback));
        }

        // v3.1: ship a verified, audio-only source plug-in with the installer. The plug-in
        // is enabled by default; the online-search compliance gate still applies on first use.
        private async void RegisterBuiltInPlugins()
        {
            try
            {
                string dll = Path.Combine(AppContext.BaseDirectory, "plugins",
                    "MusicPlayer.Plugins.Bilibili.dll");
                if (!File.Exists(dll)) return;
                await AppServices.PluginManager.RegisterBuiltInAsync(dll, CancellationToken.None)
                    .ConfigureAwait(true);
                SaveStateQuietly();
            }
            catch (Exception)
            {
                // Built-in registration is best effort; never break startup.
            }
        }

        // F13/F5: prepare the last track at its saved offset in a paused state.
        // Restore only sets up the decoder and never starts audio output, so there is no
        // sound spike at startup. StateChanged is raised and picked up by the view model.
        private void RestorePlayback()
        {
            try
            {
                string trackId = _state.CurrentTrackId;
                if (string.IsNullOrWhiteSpace(trackId)) return;

                Track track = Library.Tracks.FirstOrDefault(t => t.Id == trackId);
                if (track == null)
                {
                    ShowInfo("上次播放的曲目已不在曲库中，已跳过续播。");
                    return;
                }
                if (track.Status != TrackStatus.Ready ||
                    string.IsNullOrWhiteSpace(track.Path) || !File.Exists(track.Path))
                {
                    ShowInfo("上次播放的曲目文件已失效，已跳过续播。");
                    return;
                }

                TimeSpan startAt = TimeSpan.FromSeconds(Math.Max(0d, _state.PositionSeconds));
                Playback.Restore(trackId, startAt);
            }
            catch (Exception ex)
            {
                ShowError("恢复上次播放进度失败：" + FriendlyMessage(ex));
            }
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            SaveState();
            try { Playback?.Dispose(); } catch (Exception) { /* best effort on exit */ }
        }

        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            SaveStateQuietly();
            ShowError("发生未处理的错误：" + FriendlyMessage(e.Exception));
            e.Handled = true;
        }

        internal void SaveState()
        {
            try
            {
                if (Store == null) return;
                AppState state = _state ?? new AppState();

                state.Library = Library == null ? new List<Track>() : Library.Tracks.ToList();
                state.Queue = Queue == null ? new List<string>() : Queue.TrackIds.ToList();

                // F2: persist the "favorites only" filter from the live view model.
                state.FavoritesOnlyFilter = _mainWindow?.ViewModel.FavoritesOnly ?? _state.FavoritesOnlyFilter;

                // Persist plug-in install/enable state across restarts (v3.1).
                state.Plugins = AppServices.PluginManager.Plugins.ToList();

                if (Playback != null)
                {
                    PlaybackSnapshot snapshot = Playback.Snapshot;
                    state.Volume = Clamp01(snapshot.Volume);
                    state.Muted = snapshot.Muted;
                    state.PlayMode = snapshot.Mode;
                    state.CurrentTrackId = snapshot.CurrentTrackId;
                    state.PositionSeconds = snapshot.Position.TotalSeconds;
                }

                Store.Save(state);
                _state = state;
            }
            catch (Exception)
            {
                // State saving is best effort; never surface raw exceptions to the user.
            }
        }

        private void SaveStateQuietly()
        {
            try { SaveState(); } catch (Exception) { /* ignore */ }
        }

        // Detailed startup failure log for diagnosis. Kept minimal and local-only.
        private static void WriteStartupDiagnostic(Exception ex)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "YoMusicPlayer", "logs");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "startup-error.log");
                File.AppendAllText(file,
                    DateTime.Now.ToString("o") + " startup failed\r\n" + ex.ToString() + "\r\n\r\n");
            }
            catch (Exception)
            {
                // best effort: never mask the original failure
            }
        }

        internal static void ShowError(string message)
        {
            MessageBox.Show(message, AppBrand.Name + " - 错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        internal static void ShowInfo(string message)
        {
            MessageBox.Show(message, AppBrand.Name, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static double Clamp01(double value)
        {
            if (double.IsNaN(value)) return 1d;
            return value < 0d ? 0d : (value > 1d ? 1d : value);
        }

        // All user-visible errors are Chinese; raw exception text is never shown.
        private static string FriendlyMessage(Exception ex)
        {
            if (ex is IOException) return "文件读写失败，请检查文件是否被占用或已损坏。";
            if (ex is UnauthorizedAccessException) return "没有访问权限，请检查文件所在位置。";
            if (ex is ArgumentException) return "参数无效，请重试。";
            if (ex is InvalidOperationException) return "当前操作无法完成，请稍后重试。";
            return "发生了未知错误，请稍后重试。";
        }
    }
}

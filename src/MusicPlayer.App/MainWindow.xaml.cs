using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MusicPlayer.App.ViewModels;
using MusicPlayer.App.Views;
using MusicPlayer.Core;

namespace MusicPlayer.App
{
    public partial class MainWindow : Window
    {
        private readonly ShellViewModel _shell;

        // App.SaveState reads the player view model through this property (v2 contract).
        internal MainViewModel ViewModel { get { return _shell.Player; } }

        public MainWindow(MainViewModel player)
        {
            InitializeComponent();

            Func<ComplianceFeature, bool> ensure = EnsureCompliance;
            Action<string, string> showError = (title, message) =>
                App.ShowError(string.IsNullOrWhiteSpace(title) ? message : title + "：" + message);
            Action<string> showInfo = App.ShowInfo;

            _shell = new ShellViewModel(player, ensure, showError, showInfo, ConfirmAction);
            DataContext = _shell;
        }

        // ---------- Compliance / confirmation ----------

        private bool EnsureCompliance(ComplianceFeature feature)
        {
            try
            {
                if (App.Compliance.IsAcknowledged(feature)) return true;
                var dialog = new ComplianceDialog(feature) { Owner = this };
                bool? result = dialog.ShowDialog();
                if (result == true && dialog.Accepted)
                {
                    App.Compliance.Acknowledge(feature);
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                App.ShowError("合规确认失败：" + Friendly(ex));
                return false;
            }
        }

        private bool ConfirmAction(string title, string message)
        {
            return MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning)
                == MessageBoxResult.Yes;
        }

        private static string Friendly(Exception ex)
        {
            if (ex is System.IO.IOException) return "文件读写失败，请检查相关目录。";
            if (ex is UnauthorizedAccessException) return "没有访问权限，请检查文件所在位置。";
            return "操作未能完成，请稍后重试。";
        }

        private void ThemeButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ThemeManager.Toggle();
                var cfg = App.Config;
                cfg.Ui.ThemeMode = ThemeManager.Current;
                AppServices.ConfigStore.Save(cfg);
                if (ThemeGlyph != null)
                    ThemeGlyph.Text = ThemeManager.Current == ThemeManager.Dark
                        ? "\uE708" : "\uE708"; // brightness glyph for both modes
            }
            catch (Exception ex) { App.ShowError("切换主题失败：" + ex.Message); }
        }

        // ---------- Navigation ----------

        private void NavHome_Click(object sender, RoutedEventArgs e) { _shell.Navigate("Home"); CloseNavPopup(); }
        private void NavSearch_Click(object sender, RoutedEventArgs e) { _shell.Navigate("Search"); CloseNavPopup(); }
        private void NavOnline_Click(object sender, RoutedEventArgs e) { _shell.Navigate("Online"); CloseNavPopup(); }
        private void NavLibrary_Click(object sender, RoutedEventArgs e) { _shell.NavigateLibrary(false); CloseNavPopup(); }
        private void NavFavorite_Click(object sender, RoutedEventArgs e) { _shell.NavigateLibrary(true); CloseNavPopup(); }
        private void NavRecent_Click(object sender, RoutedEventArgs e) { _shell.NavigateLibrary(false); CloseNavPopup(); }
        private void NavRanking_Click(object sender, RoutedEventArgs e) { _shell.Navigate("Ranking"); CloseNavPopup(); }
        private void NavPlaylists_Click(object sender, RoutedEventArgs e) { _shell.Navigate("Playlists"); CloseNavPopup(); }
        private void NavDownloads_Click(object sender, RoutedEventArgs e) { _shell.Navigate("Downloads"); CloseNavPopup(); }
        private void NavTranscodes_Click(object sender, RoutedEventArgs e) { _shell.Navigate("Transcodes"); CloseNavPopup(); }
        private void NavPlugins_Click(object sender, RoutedEventArgs e) { _shell.Navigate("Plugins"); CloseNavPopup(); }
        private void NavNowPlaying_Click(object sender, RoutedEventArgs e) { _shell.OpenNowPlaying(); CloseNavPopup(); }

        private void NowPlayingBar_Click(object sender, MouseButtonEventArgs e)
        {
            _shell.OpenNowPlaying();
        }

        private void MenuButton_Click(object sender, RoutedEventArgs e)
        {
            NavPopup.IsOpen = !NavPopup.IsOpen;
        }

        private void CloseNavPopup()
        {
            if (NavPopup.IsOpen) NavPopup.IsOpen = false;
        }

        // ---------- Global search ----------

        private void GlobalSearch_Click(object sender, RoutedEventArgs e)
        {
            _shell.GlobalSearch();
        }

        private void GlobalSearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _shell.GlobalSearch();
                e.Handled = true;
            }
        }

        // ---------- Responsive layout (P0): Wide / Compact / Narrow ----------

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            string state = ActualWidth >= 1100d ? "Wide" : (ActualWidth >= 800d ? "Compact" : "Narrow");
            VisualStateManager.GoToState(NavPanel, state, true);
            if (state == "Narrow") MenuButton.Visibility = Visibility.Visible;
            else MenuButton.Visibility = Visibility.Collapsed;
            if (state != "Narrow") CloseNavPopup();
        }

        // ---------- Playback transport (delegates to player; state logic unchanged) ----------

        private void PlayPause_Click(object sender, RoutedEventArgs e)
        {
            _shell.Player.TogglePlayPause();
        }

        private void Previous_Click(object sender, RoutedEventArgs e)
        {
            _shell.Player.Previous();
        }

        private void Next_Click(object sender, RoutedEventArgs e)
        {
            _shell.Player.Next();
        }

        private void Mute_Click(object sender, RoutedEventArgs e)
        {
            _shell.Player.ToggleMute();
        }

        private void Mode_Click(object sender, RoutedEventArgs e)
        {
            _shell.Player.CycleMode();
        }

        private void SeekSlider_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            _shell.Player.IsSeekDragging = true;
        }

        private void SeekSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_shell.Player.IsSeekDragging) return;
            _shell.Player.IsSeekDragging = false;
            _shell.Player.Seek(SeekSlider.Value);
        }

        // ---------- Drag and drop ----------

        private void Window_DragEnter(object sender, DragEventArgs e)
        {
            ApplyDragEffect(e);
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            ApplyDragEffect(e);
        }

        private static void ApplyDragEffect(DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            StartImport(files);
        }

        private async void StartImport(System.Collections.Generic.IEnumerable<string> paths)
        {
            await _shell.Player.ImportAsync(paths, result =>
            {
                if (result == null) return;
                string message = "导入完成：新增 " + result.Added + " 首，跳过 " + result.Skipped + " 首。";
                if (result.Messages != null && result.Messages.Count > 0)
                    message += Environment.NewLine + string.Join(Environment.NewLine, result.Messages);
                App.ShowInfo(message);
            });
        }

        // ---------- Shortcuts ----------

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.OriginalSource is TextBox) return;
            bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            switch (e.Key)
            {
                case Key.Space:
                    if (ctrl) return;
                    _shell.Player.TogglePlayPause();
                    e.Handled = true;
                    break;
                case Key.Right:
                    if (!ctrl) return;
                    _shell.Player.Next();
                    e.Handled = true;
                    break;
                case Key.Left:
                    if (!ctrl) return;
                    _shell.Player.Previous();
                    e.Handled = true;
                    break;
                case Key.Up:
                    if (!ctrl) return;
                    _shell.Player.VolumeUp();
                    e.Handled = true;
                    break;
                case Key.Down:
                    if (!ctrl) return;
                    _shell.Player.VolumeDown();
                    e.Handled = true;
                    break;
                case Key.M:
                    if (ctrl) return;
                    _shell.Player.ToggleMute();
                    e.Handled = true;
                    break;
            }
        }
    }
}

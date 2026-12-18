using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MusicPlayer.App.ViewModels;
using MusicPlayer.Core;

namespace MusicPlayer.App.Views
{
    public partial class LibraryPanel : UserControl
    {
        private readonly MainViewModel _model;
        private readonly DispatcherTimer _searchTimer;

        public LibraryPanel(MainViewModel model)
        {
            InitializeComponent();
            _model = model;
            DataContext = _model;
            _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _searchTimer.Tick += SearchTimer_Tick;
            FavoritesOnlyBox.IsChecked = _model.FavoritesOnly;
        }

        // Called by the shell when navigating to the Favorites entry.
        public void ApplyFavoritesFilter(bool favoritesOnly)
        {
            _model.FavoritesOnly = favoritesOnly;
            FavoritesOnlyBox.IsChecked = favoritesOnly;
            _model.RefreshVisibleTracks();
        }

        private void SearchTimer_Tick(object sender, EventArgs e)
        {
            _searchTimer.Stop();
            _model.SearchText = SearchBox.Text;
            _model.RefreshVisibleTracks();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private void FavoritesOnly_Changed(object sender, RoutedEventArgs e)
        {
            _model.FavoritesOnly = FavoritesOnlyBox.IsChecked == true;
            _model.RefreshVisibleTracks();
        }

        private void ImportFiles_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择音乐文件",
                Multiselect = true,
                Filter = "音频文件|*.mp3;*.wav;*.flac;*.ogg;*.oga;*.m4a;*.aac;*.mp4|所有文件|*.*"
            };
            if (dialog.ShowDialog() == true)
                StartImport(dialog.FileNames);
        }

        private void ImportFolder_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择音乐文件夹" };
            if (dialog.ShowDialog() == true)
                StartImport(new[] { dialog.FolderName });
        }

        private async void StartImport(IEnumerable<string> paths)
        {
            await _model.ImportAsync(paths, result =>
            {
                if (result == null) return;
                string message = "导入完成：新增 " + result.Added + " 首，跳过 " + result.Skipped + " 首。";
                if (result.Messages != null && result.Messages.Count > 0)
                    message += Environment.NewLine + string.Join(Environment.NewLine, result.Messages);
                App.ShowInfo(message);
            });
        }

        private void RemoveMissing_Click(object sender, RoutedEventArgs e)
        {
            _model.RemoveMissing();
        }

        private TrackViewModel SelectedTrack
        {
            get { return TrackList.SelectedItem as TrackViewModel; }
        }

        private void TrackList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            _model.PlayTrack(SelectedTrack);
        }

        private void Star_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button == null) return;
            _model.ToggleFavorite(button.Tag as string);
        }

        private void MenuEnqueue_Click(object sender, RoutedEventArgs e)
        {
            TrackViewModel track = SelectedTrack;
            if (track != null) _model.EnqueueTrack(track, false);
        }

        private void MenuPlayNext_Click(object sender, RoutedEventArgs e)
        {
            TrackViewModel track = SelectedTrack;
            if (track != null) _model.EnqueueTrack(track, true);
        }

        private void MenuFavorite_Click(object sender, RoutedEventArgs e)
        {
            TrackViewModel track = SelectedTrack;
            if (track != null) _model.ToggleFavorite(track.Id);
        }

        private void MenuRemove_Click(object sender, RoutedEventArgs e)
        {
            TrackViewModel track = SelectedTrack;
            if (track != null) _model.RemoveTrack(track.Id);
        }

        private void MenuRemoveMissing_Click(object sender, RoutedEventArgs e)
        {
            _model.RemoveMissing();
        }

        private void QueueList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            _model.PlayQueueAt(QueueList.SelectedIndex);
        }

        private void QueueMoveUp_Click(object sender, RoutedEventArgs e)
        {
            int index = QueueList.SelectedIndex;
            if (index > 0) _model.MoveQueueItem(index, index - 1);
        }

        private void QueueMoveDown_Click(object sender, RoutedEventArgs e)
        {
            int index = QueueList.SelectedIndex;
            if (index >= 0 && index < _model.QueueItems.Count - 1)
                _model.MoveQueueItem(index, index + 1);
        }

        private void QueueRemove_Click(object sender, RoutedEventArgs e)
        {
            _model.RemoveQueueAt(QueueList.SelectedIndex);
        }

        private void QueueClear_Click(object sender, RoutedEventArgs e)
        {
            _model.ClearQueue();
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using MusicPlayer.App.ViewModels;

namespace MusicPlayer.App.Views
{
    public partial class DownloadPanel : UserControl
    {
        public DownloadPanel()
        {
            InitializeComponent();
        }

        private DownloadViewModel Model { get { return DataContext as DownloadViewModel; } }

        private void Enqueue_Click(object sender, RoutedEventArgs e)
        {
            Model?.EnqueueBatch();
        }

        private void Pause_Click(object sender, RoutedEventArgs e)
        {
            Model?.Pause(DownloadList.SelectedItem as DownloadJobViewModel);
        }

        private void Resume_Click(object sender, RoutedEventArgs e)
        {
            Model?.Resume(DownloadList.SelectedItem as DownloadJobViewModel);
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Model?.Cancel(DownloadList.SelectedItem as DownloadJobViewModel);
        }

        private void Retry_Click(object sender, RoutedEventArgs e)
        {
            Model?.Retry(DownloadList.SelectedItem as DownloadJobViewModel);
        }
    }
}

using System;
using System.Windows;
using System.Windows.Controls;

namespace MusicPlayer.App.Views
{
    public partial class DiscoveryPanel : UserControl
    {
        public DiscoveryPanel()
        {
            InitializeComponent();
        }

        // Raised when the user clicks the "plugin manager" link in the empty state.
        public event EventHandler OpenPluginsRequested;

        private void OpenPlugins_Click(object sender, RoutedEventArgs e)
        {
            OpenPluginsRequested?.Invoke(this, EventArgs.Empty);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            (DataContext as ViewModels.DiscoveryViewModel)?.Reload();
        }

        private void Play_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            (DataContext as ViewModels.DiscoveryViewModel)?.Play(
                button?.DataContext as ViewModels.SearchResultItemViewModel);
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using MusicPlayer.App.ViewModels;

namespace MusicPlayer.App.Views
{
    public partial class PluginsPanel : UserControl
    {
        public PluginsPanel()
        {
            InitializeComponent();
        }

        private PluginsViewModel Model { get { return DataContext as PluginsViewModel; } }

        private void Install_Click(object sender, RoutedEventArgs e)
        {
            Model?.Install();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Model?.Reload();
        }

        private void InstallFromUrl_Click(object sender, RoutedEventArgs e)
        {
            Model?.InstallFromUrl(PluginUrlBox.Text);
        }

        private void Enable_Click(object sender, RoutedEventArgs e)
        {
            Model?.Enable(PluginList.SelectedItem as PluginViewModel);
        }

        private void Disable_Click(object sender, RoutedEventArgs e)
        {
            Model?.Disable(PluginList.SelectedItem as PluginViewModel);
        }

        private void Uninstall_Click(object sender, RoutedEventArgs e)
        {
            Model?.Uninstall(PluginList.SelectedItem as PluginViewModel);
        }
    }
}

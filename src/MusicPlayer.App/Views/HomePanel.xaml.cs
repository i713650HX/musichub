using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MusicPlayer.App.ViewModels;

namespace MusicPlayer.App.Views
{
    public partial class HomePanel : UserControl
    {
        private readonly Action<string> _navigate;

        public HomePanel(Action<string> navigate, HomeViewModel model)
        {
            InitializeComponent();
            _navigate = navigate;
            DataContext = model;
        }

        public void OnShow()
        {
            (DataContext as HomeViewModel)?.OnShow();
        }

        private void GoLibrary_Click(object sender, MouseButtonEventArgs e)
        {
            _navigate?.Invoke("Library");
        }

        private void GoSearch_Click(object sender, MouseButtonEventArgs e)
        {
            _navigate?.Invoke("Search");
        }

        private void GoDownloads_Click(object sender, MouseButtonEventArgs e)
        {
            _navigate?.Invoke("Downloads");
        }

        private void GoPlugins_Click(object sender, MouseButtonEventArgs e)
        {
            _navigate?.Invoke("Plugins");
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            (DataContext as HomeViewModel)?.Reload();
        }

        private void PlayCard_Click(object sender, MouseButtonEventArgs e)
        {
            var border = sender as Border;
            (DataContext as HomeViewModel)?.Play(
                border?.DataContext as SearchResultItemViewModel);
        }
    }
}

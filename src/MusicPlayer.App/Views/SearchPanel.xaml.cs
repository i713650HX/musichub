using System.Windows;
using System.Windows.Controls;
using MusicPlayer.App.ViewModels;

namespace MusicPlayer.App.Views
{
    public partial class SearchPanel : UserControl
    {
        public SearchPanel()
        {
            InitializeComponent();
        }

        private SearchViewModel Model { get { return DataContext as SearchViewModel; } }

        private void Play_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            Model?.Play(button?.DataContext as SearchResultItemViewModel);
        }

        private void Download_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            Model?.Download(button?.DataContext as SearchResultItemViewModel);
        }

        private void PrevPage_Click(object sender, RoutedEventArgs e)
        {
            Model?.PrevPage();
        }

        private void NextPage_Click(object sender, RoutedEventArgs e)
        {
            Model?.NextPage();
        }
    }
}

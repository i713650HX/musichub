using System.Windows;
using System.Windows.Controls;
using MusicPlayer.App.ViewModels;

namespace MusicPlayer.App.Views
{
    public partial class OnlinePanel : UserControl
    {
        public OnlinePanel()
        {
            InitializeComponent();
        }

        private OnlineViewModel Model { get { return DataContext as OnlineViewModel; } }

        private void Play_Click(object sender, RoutedEventArgs e)
        {
            Model?.Play();
        }

        private void Download_Click(object sender, RoutedEventArgs e)
        {
            Model?.Download();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Model?.CancelPending();
        }
    }
}

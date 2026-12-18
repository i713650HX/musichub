using System.Windows;
using System.Windows.Controls;
using MusicPlayer.App.ViewModels;

namespace MusicPlayer.App.Views
{
    public partial class TranscodePanel : UserControl
    {
        public TranscodePanel()
        {
            InitializeComponent();
        }

        private TranscodeViewModel Model { get { return DataContext as TranscodeViewModel; } }

        private void ChooseDir_Click(object sender, RoutedEventArgs e)
        {
            Model?.ChooseOutputDirectory();
        }

        private void AddAndStart_Click(object sender, RoutedEventArgs e)
        {
            Model?.AddAndStart();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Model?.Cancel(TranscodeList.SelectedItem as TranscodeJobViewModel);
        }
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MusicPlayer.App.ViewModels;

namespace MusicPlayer.App.Views
{
    public partial class NowPlayingPanel : UserControl
    {
        private readonly MainViewModel _player;
        private readonly System.Windows.Threading.DispatcherTimer _vinylTimer;

        public NowPlayingPanel(MainViewModel player)
        {
            InitializeComponent();
            _player = player;
            DataContext = _player;
            _vinylTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(40)
            };
            _vinylTimer.Tick += (_, __) =>
            {
                // Poll the play state so the vinyl tracks play/pause from anywhere.
                if (_player.IsPlaying)
                {
                    if (VinylRotate != null) VinylRotate.Angle = (VinylRotate.Angle + 1.2) % 360;
                }
            };
            Loaded += (_, __) => _vinylTimer.Start();
            Unloaded += (_, __) => _vinylTimer.Stop();
        }

        public event EventHandler BackRequested;

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            BackRequested?.Invoke(this, EventArgs.Empty);
        }

        private void PlayPause_Click(object sender, RoutedEventArgs e)
        {
            _player.TogglePlayPause();
        }

        private void Previous_Click(object sender, RoutedEventArgs e)
        {
            _player.Previous();
        }

        private void Next_Click(object sender, RoutedEventArgs e)
        {
            _player.Next();
        }

        private void Mute_Click(object sender, RoutedEventArgs e)
        {
            _player.ToggleMute();
        }

        private void Mode_Click(object sender, RoutedEventArgs e)
        {
            _player.CycleMode();
        }

        private void SeekSlider_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            _player.IsSeekDragging = true;
        }

        private void SleepTimer_Click(object sender, RoutedEventArgs e)
        {
            SleepPopup.IsOpen = !SleepPopup.IsOpen;
        }

        private void SetSleep(int minutes)
        {
            _player.SetSleepTimer(minutes);
            SleepPopup.IsOpen = false;
        }

        private void SleepOff_Click(object sender, RoutedEventArgs e) { SetSleep(0); }
        private void Sleep15_Click(object sender, RoutedEventArgs e) { SetSleep(15); }
        private void Sleep30_Click(object sender, RoutedEventArgs e) { SetSleep(30); }
        private void Sleep45_Click(object sender, RoutedEventArgs e) { SetSleep(45); }
        private void Sleep60_Click(object sender, RoutedEventArgs e) { SetSleep(60); }

        private void SeekSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_player.IsSeekDragging) return;
            _player.IsSeekDragging = false;
            var slider = sender as Slider;
            if (slider != null) _player.Seek(slider.Value);
        }
    }
}

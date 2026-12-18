using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using MusicPlayer.Core;

namespace MusicPlayer.App.ViewModels
{
    // Wraps a Core Track for display. Unavailable files are shown greyed out.
    public sealed class TrackViewModel : INotifyPropertyChanged
    {
        private Track _model;
        private bool _isCurrent;

        public TrackViewModel(Track model)
        {
            _model = model;
        }

        public void Refresh(Track model)
        {
            _model = model;
            OnPropertyChanged(null);
        }

        public string Id { get { return _model == null ? string.Empty : _model.Id; } }
        public string FilePath { get { return _model == null ? string.Empty : _model.Path; } }

        public string Title
        {
            get
            {
                if (_model == null) return string.Empty;
                return string.IsNullOrWhiteSpace(_model.Title) ? _model.FileName : _model.Title;
            }
        }

        public string Artist { get { return _model == null ? string.Empty : (_model.Artist ?? string.Empty); } }
        public string Album { get { return _model == null ? string.Empty : (_model.Album ?? string.Empty); } }
        public string Format { get { return _model == null ? string.Empty : (_model.Format ?? string.Empty); } }
        public TimeSpan Duration { get { return _model == null ? TimeSpan.Zero : _model.Duration; } }
        public string DurationText { get { return FormatDuration(Duration); } }

        public bool IsFavorite { get { return _model != null && _model.IsFavorite; } }
        public string StarText { get { return IsFavorite ? "★" : "☆"; } }

        // Status is an enum in Core; compare its name to avoid enum-type coupling.
        private string StatusKey { get { return _model == null ? string.Empty : Convert.ToString(_model.Status); } }
        public string StatusText { get { return TranslateStatus(StatusKey); } }
        public bool IsAvailable { get { return StatusKey == "Ready"; } }
        public string StatusMessage { get { return _model == null ? string.Empty : (_model.StatusMessage ?? string.Empty); } }

        public string ToolTipText
        {
            get
            {
                string tip = Title + Environment.NewLine + "文件：" + FilePath;
                if (!IsAvailable) tip += Environment.NewLine + "状态：" + StatusText +
                    (string.IsNullOrWhiteSpace(StatusMessage) ? string.Empty : "（" + StatusMessage + "）");
                return tip;
            }
        }

        public bool IsCurrent
        {
            get { return _isCurrent; }
            set
            {
                if (_isCurrent == value) return;
                _isCurrent = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        private static string FormatDuration(TimeSpan value)
        {
            if (value.TotalSeconds <= 0) return "0:00";
            int total = (int)Math.Round(value.TotalSeconds);
            return (total / 60).ToString() + ":" + (total % 60).ToString("00");
        }

        private static string TranslateStatus(string key)
        {
            switch (key)
            {
                case "Ready": return "正常";
                case "Missing": return "文件缺失";
                case "Unreadable": return "无法读取";
                case "Unsupported": return "格式不支持";
                default: return "未知";
            }
        }
    }
}

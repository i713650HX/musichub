using MusicPlayer.Core;

namespace MusicPlayer.App.ViewModels
{
    public sealed class DownloadJobViewModel : ViewModelBase
    {
        private DownloadJob _model;

        public DownloadJobViewModel(DownloadJob model)
        {
            _model = model;
        }

        public void Refresh(DownloadJob model)
        {
            _model = model;
            OnPropertyChanged(null);
        }

        public string Id { get { return _model == null ? string.Empty : _model.Id; } }
        public string SourceUrl { get { return _model == null ? string.Empty : _model.SourceUrl; } }

        public string FileName
        {
            get
            {
                if (_model == null) return string.Empty;
                if (!string.IsNullOrWhiteSpace(_model.FileName)) return _model.FileName;
                string path = _model.FinalPath ?? string.Empty;
                int slash = path.LastIndexOfAny(new[] { '/', '\\' });
                return slash >= 0 && slash < path.Length - 1 ? path.Substring(slash + 1) : path;
            }
        }

        public string StatusText
        {
            get
            {
                if (_model == null) return string.Empty;
                switch (_model.Status)
                {
                    case "Queued": return "排队中";
                    case "Running": return "下载中";
                    case "Paused": return "已暂停";
                    case "Completed": return "已完成";
                    case "Failed": return "失败";
                    case "Canceled": return "已取消";
                    default: return _model.Status;
                }
            }
        }

        // Numeric percentage only, no chart/graph. TotalBytes < 0 means unknown size.
        public string ProgressText
        {
            get
            {
                if (_model == null) return "0%";
                if (_model.TotalBytes > 0)
                {
                    double p = (double)_model.ReceivedBytes / _model.TotalBytes * 100d;
                    if (p < 0d) p = 0d;
                    if (p > 100d) p = 100d;
                    return ((int)p) + "%";
                }
                return _model.Status == "Completed" ? "100%" : "—";
            }
        }

        public double ProgressValue
        {
            get
            {
                if (_model == null || _model.TotalBytes <= 0)
                    return _model != null && _model.Status == "Completed" ? 100d : 0d;
                double p = (double)_model.ReceivedBytes / _model.TotalBytes * 100d;
                if (p < 0d) p = 0d;
                if (p > 100d) p = 100d;
                return p;
            }
        }

        public string SpeedText
        {
            get
            {
                if (_model == null || _model.SpeedBytesPerSec <= 0) return string.Empty;
                double v = _model.SpeedBytesPerSec;
                if (v >= 1024d * 1024d) return (v / 1024d / 1024d).ToString("0.0") + " MB/s";
                if (v >= 1024d) return (v / 1024d).ToString("0.0") + " KB/s";
                return ((int)v) + " B/s";
            }
        }

        public int RetryCount { get { return _model == null ? 0 : _model.RetryCount; } }
        public string ErrorMessage { get { return _model == null ? string.Empty : _model.ErrorMessage; } }

        public bool CanPause { get { return _model != null && _model.Status == "Running"; } }
        public bool CanResume { get { return _model != null && _model.Status == "Paused"; } }
        public bool CanCancel
        {
            get
            {
                if (_model == null) return false;
                return _model.Status == "Queued" || _model.Status == "Running" || _model.Status == "Paused";
            }
        }
        public bool CanRetry { get { return _model != null && _model.Status == "Failed"; } }
    }
}

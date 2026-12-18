using MusicPlayer.Core;

namespace MusicPlayer.App.ViewModels
{
    public sealed class TranscodeJobViewModel : ViewModelBase
    {
        private TranscodeJob _model;

        public TranscodeJobViewModel(TranscodeJob model)
        {
            _model = model;
        }

        public void Refresh(TranscodeJob model)
        {
            _model = model;
            OnPropertyChanged(null);
        }

        public string Id { get { return _model == null ? string.Empty : _model.Id; } }
        public string FileName { get { return _model == null ? string.Empty : _model.FileName; } }
        public string SourcePath { get { return _model == null ? string.Empty : _model.SourcePath; } }
        public string OutputPath { get { return _model == null ? string.Empty : _model.OutputPath; } }

        public string StatusText
        {
            get
            {
                if (_model == null) return string.Empty;
                switch (_model.Status)
                {
                    case "Queued": return "排队中";
                    case "Running": return "转码中";
                    case "Completed": return "已完成";
                    case "Failed": return "失败";
                    case "Canceled": return "已取消";
                    default: return _model.Status;
                }
            }
        }

        public string FormatText { get { return _model == null ? string.Empty : _model.OutputFormat; } }

        // Numeric percentage driven by Progress01 (0..1). No chart/graph.
        public string ProgressText
        {
            get
            {
                if (_model == null) return "0%";
                double p = _model.Progress01 * 100d;
                if (p < 0d) p = 0d;
                if (p > 100d) p = 100d;
                return ((int)p) + "%";
            }
        }

        public double ProgressValue
        {
            get
            {
                if (_model == null) return 0d;
                double p = _model.Progress01 * 100d;
                if (p < 0d) p = 0d;
                if (p > 100d) p = 100d;
                return p;
            }
        }

        public string ErrorMessage { get { return _model == null ? string.Empty : _model.ErrorMessage; } }

        public bool CanCancel
        {
            get
            {
                if (_model == null) return false;
                return _model.Status == "Queued" || _model.Status == "Running";
            }
        }
    }
}

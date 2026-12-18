using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using MusicPlayer.Core;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.App.ViewModels
{
    // One search result card. Cover is loaded via Core ICoverCache; no bundled/generated images.
    public sealed class SearchResultItemViewModel : ViewModelBase
    {
        private readonly ICoverCache _covers;
        private readonly SearchResultItem _model;
        private BitmapImage _cover;

        public SearchResultItemViewModel(SearchResultItem model, ICoverCache covers)
        {
            _model = model;
            _covers = covers;
        }

        public SearchResultItem Model { get { return _model; } }
        public string Id { get { return _model == null ? string.Empty : _model.Id; } }
        public string Title { get { return _model == null ? string.Empty : _model.Title; } }
        public string Artist { get { return _model == null ? string.Empty : _model.Artist; } }
        public string Site { get { return _model == null ? string.Empty : _model.Site; } }
        public string DurationText { get { return _model == null ? string.Empty : _model.DurationText; } }
        public bool IsPlayable { get { return _model != null && _model.IsPlayable; } }

        public string PlayableText
        {
            get
            {
                if (_model == null) return string.Empty;
                if (_model.IsPlayable) return "可播放";
                if (_model.IsPaywalled) return "付费内容（已过滤）";
                if (_model.RequiresLogin) return "需要登录（已过滤）";
                if (_model.IsTrial) return "试听（已过滤）";
                return string.IsNullOrWhiteSpace(_model.Reason) ? "不可播放" : _model.Reason;
            }
        }

        public BitmapImage Cover
        {
            get { return _cover; }
            private set { SetProperty(ref _cover, value); }
        }

        public bool HasCover { get { return _cover != null; } }

        public async Task LoadCoverAsync(CancellationToken ct)
        {
            if (_covers == null || _model == null || string.IsNullOrWhiteSpace(_model.CoverUrl)) return;
            try
            {
                string path = await _covers.GetCoverPathAsync(_model.CoverUrl, ct);
                if (string.IsNullOrWhiteSpace(path) || ct.IsCancellationRequested) return;
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(path, UriKind.Absolute);
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();
                if (image.CanFreeze) image.Freeze();
                Cover = image;
                OnPropertyChanged(nameof(HasCover));
            }
            catch (Exception)
            {
                // Cover failure must not break the card; keep the glyph placeholder.
                Cover = null;
            }
        }
    }
}

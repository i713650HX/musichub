using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using MusicPlayer.Core;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.App.ViewModels
{
    // NetEase-style discovery home: a wall of playlist-like cards fed by the
    // built-in plug-in's "popular" feed, plus quick entries. All audio-only.
    public sealed class HomeViewModel : INotifyPropertyChanged
    {
        private readonly IOnlineSearchService _search;
        private readonly ICoverCache _covers;
        private readonly IPluginManager _plugins;
        private readonly Func<ComplianceFeature, bool> _ensureCompliance;
        private readonly Action<string, string> _showError;
        private readonly ObservableCollection<SearchResultItemViewModel> _recommended;
        private bool _loaded;
        private string _status = "";

        public HomeViewModel(
            IOnlineSearchService search, ICoverCache covers, IPluginManager plugins,
            Func<ComplianceFeature, bool> ensureCompliance, Action<string, string> showError)
        {
            _search = search;
            _covers = covers;
            _plugins = plugins;
            _ensureCompliance = ensureCompliance;
            _showError = showError;
            _recommended = new ObservableCollection<SearchResultItemViewModel>();
        }

        public ObservableCollection<SearchResultItemViewModel> Recommended { get { return _recommended; } }
        public string Status
        {
            get { return _status; }
            private set { if (_status == value) return; _status = value; OnPropertyChanged(); }
        }

        public void OnShow()
        {
            if (_loaded) return;
            _ = LoadAsync();
        }

        public async void Reload() { await LoadAsync(); }

        private async Task LoadAsync()
        {
            bool hasPlugin = _plugins.Plugins.Any(p =>
                p.State == PluginState.Enabled && p.Capabilities != null &&
                p.Capabilities.Any(c => string.Equals(c, "Search", StringComparison.OrdinalIgnoreCase)));
            if (!hasPlugin) { Status = "安装音源插件后显示在线推荐。"; return; }
            if (!_ensureCompliance(ComplianceFeature.Online)) return;
            Status = "正在加载推荐…";
            try
            {
                OnlineSearchPage page = await _search.SearchAsync("", 1, "popular", CancellationToken.None)
                    .ConfigureAwait(true);
                _recommended.Clear();
                foreach (SearchResultItem item in page.Items.Take(10))
                {
                    var vm = new SearchResultItemViewModel(item, _covers);
                    _recommended.Add(vm);
                    _ = vm.LoadCoverAsync(CancellationToken.None);
                }
                _loaded = true;
                Status = _recommended.Count == 0 ? "" : "";
            }
            catch (Exception ex)
            {
                Status = "推荐加载失败：" + ex.Message;
                _showError?.Invoke("加载失败", ex.Message);
            }
        }

        public async void Play(SearchResultItemViewModel item)
        {
            if (item == null || item.Model == null) return;
            if (!_ensureCompliance(ComplianceFeature.Online)) return;
            if (!item.IsPlayable) { _showError?.Invoke("无法播放", "该结果不可播放。"); return; }
            try
            {
                await _search.PlayResultAsync(item.Model, CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception ex) { _showError?.Invoke("播放失败", ex.Message); }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

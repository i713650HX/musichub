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
    // Discovery pages (ranking / hot playlists), driven by the built-in BiliBili plug-in
    // via the same search pipeline. Without an enabled plug-in it shows the familiar
    // "install a plugin" empty state instead of fake data.
    public sealed class DiscoveryViewModel : INotifyPropertyChanged
    {
        private readonly IPluginManager _plugins;
        private readonly IOnlineSearchService _search;
        private readonly ICoverCache _covers;
        private readonly Func<ComplianceFeature, bool> _ensureCompliance;
        private readonly Action<string, string> _showError;
        private readonly string _featureName;
        private readonly string _sort;
        private readonly ObservableCollection<SearchResultItemViewModel> _items;

        private bool _hasPlugin;
        private bool _loading;
        private string _status = "";
        private bool _loadedOnce;

        public DiscoveryViewModel(
            IPluginManager plugins,
            IOnlineSearchService search,
            ICoverCache covers,
            Func<ComplianceFeature, bool> ensureCompliance,
            Action<string, string> showError,
            string featureName,
            string sort)
        {
            _plugins = plugins;
            _search = search;
            _covers = covers;
            _ensureCompliance = ensureCompliance;
            _showError = showError;
            _featureName = featureName;
            _sort = sort;
            _items = new ObservableCollection<SearchResultItemViewModel>();
            _plugins.StateChanged += (_, __) => RefreshCapability();
            RefreshCapability();
        }

        public string FeatureName { get { return _featureName; } }
        public string Title { get { return _featureName; } }
        public ObservableCollection<SearchResultItemViewModel> Items { get { return _items; } }

        public bool HasPlugin
        {
            get { return _hasPlugin; }
            private set { if (_hasPlugin == value) return; _hasPlugin = value; OnPropertyChanged(); }
        }

        public bool Loading
        {
            get { return _loading; }
            private set { if (_loading == value) return; _loading = value; OnPropertyChanged(); }
        }

        public string Status
        {
            get { return _status; }
            private set { if (_status == value) return; _status = value; OnPropertyChanged(); }
        }

        public string EmptyLine1 { get { return "你还没有安装支持 " + _featureName + " 功能的插件"; } }
        public string EmptyLine2 { get { return "先去插件管理安装插件吧~"; } }

        private void RefreshCapability()
        {
            HasPlugin = _plugins.Plugins.Any(p =>
                p.State == PluginState.Enabled &&
                p.Capabilities != null &&
                p.Capabilities.Any(c => string.Equals(c, "Ranking", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(c, "Search", StringComparison.OrdinalIgnoreCase)));
        }

        // Called by the shell whenever this page is navigated to. First visit loads data;
        // later visits only refresh if the plug-in set changed.
        public void OnShow()
        {
            RefreshCapability();
            if (!_loadedOnce) _ = LoadAsync();
        }

        public async void Reload() { await LoadAsync(); }

        private async Task LoadAsync()
        {
            if (!HasPlugin) return;
            if (!_ensureCompliance(ComplianceFeature.Online)) return;
            Loading = true;
            Status = "正在加载" + _featureName + "…";
            try
            {
                OnlineSearchPage page = await _search.SearchAsync("", 1, _sort, CancellationToken.None)
                    .ConfigureAwait(true);
                _items.Clear();
                foreach (SearchResultItem item in page.Items)
                    _items.Add(new SearchResultItemViewModel(item, _covers));
                _loadedOnce = true;
                Status = _items.Count == 0 ? "暂无内容，点右上角刷新重试。" : "";
            }
            catch (Exception ex)
            {
                Status = "加载失败：" + ex.Message;
                _showError?.Invoke("加载失败", ex.Message);
            }
            finally
            {
                Loading = false;
            }
        }

        public async void Play(SearchResultItemViewModel item)
        {
            if (item == null || item.Model == null) return;
            if (!_ensureCompliance(ComplianceFeature.Online)) return;
            if (!item.IsPlayable)
            {
                _showError?.Invoke("无法播放", "该结果不可播放。");
                return;
            }
            try
            {
                PlayLaunchResult result = await _search.PlayResultAsync(item.Model, CancellationToken.None)
                    .ConfigureAwait(true);
                Status = string.IsNullOrWhiteSpace(result.Message) ? "已开始播放。" : result.Message;
            }
            catch (Exception ex)
            {
                _showError?.Invoke("播放失败", ex.Message);
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

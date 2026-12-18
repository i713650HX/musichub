using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using MusicPlayer.Core;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.App.ViewModels
{
    public sealed class SearchViewModel : ViewModelBase
    {
        private const int MaxPages = 10;

        private readonly IOnlineSearchService _search;
        private readonly ICoverCache _covers;
        private readonly IPluginManager _plugins;
        private readonly AppConfig _config;
        private readonly Func<ComplianceFeature, bool> _ensureCompliance;
        private readonly Action<string, string> _showError;
        private readonly Action<string> _showInfo;
        private readonly Dispatcher _dispatcher;
        private readonly ObservableCollection<SearchResultItemViewModel> _items;
        private readonly ObservableCollection<SourceOptionViewModel> _sources;
        private bool _allSources = true;
        private CancellationTokenSource _cts;

        private string _keyword = string.Empty;
        private int _page = 1;
        private bool _hasMore;
        private int _filteredCount;
        private int _totalCount;
        private string _statusText = string.Empty;
        private bool _isBusy;

        public SearchViewModel(
            IOnlineSearchService search,
            ICoverCache covers,
            IPluginManager plugins,
            AppConfig config,
            Func<ComplianceFeature, bool> ensureCompliance,
            Action<string, string> showError,
            Action<string> showInfo)
        {
            _search = search;
            _covers = covers;
            _plugins = plugins;
            _config = config;
            _ensureCompliance = ensureCompliance;
            _showError = showError;
            _showInfo = showInfo;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _items = new ObservableCollection<SearchResultItemViewModel>();
            _sources = new ObservableCollection<SourceOptionViewModel>();

            _search.StateChanged += OnStateChanged;
            RefreshSources();
        }

        public ObservableCollection<SearchResultItemViewModel> Items { get { return _items; } }
        public ObservableCollection<SourceOptionViewModel> Sources { get { return _sources; } }
        public string ComplianceNoticeText { get { return Views.ComplianceNotice.Statement; } }

        public bool AllSources
        {
            get { return _allSources; }
            set
            {
                if (SetProperty(ref _allSources, value))
                {
                    foreach (SourceOptionViewModel s in _sources) s.IsSelected = !value;
                    SyncSelectedPluginIds();
                }
            }
        }

        public string SourcesSummary
        {
            get
            {
                if (_allSources) return "全部音源";
                int count = _sources.Count;
                if (count == 0) return "无可用音源";
                return "已选 " + count + " 个音源";
            }
        }

        public string Keyword
        {
            get { return _keyword; }
            set { SetProperty(ref _keyword, value); }
        }

        public int Page
        {
            get { return _page; }
            private set { SetProperty(ref _page, value); OnPropertyChanged(nameof(PageText)); }
        }

        public string PageText { get { return "第 " + _page + " / " + MaxPages + " 页"; } }

        public bool CanPrev { get { return _page > 1 && !_isBusy; } }
        public bool CanNext { get { return _hasMore && _page < MaxPages && !_isBusy; } }

        public int FilteredCount
        {
            get { return _filteredCount; }
            private set { SetProperty(ref _filteredCount, value); OnPropertyChanged(nameof(FilteredNotice)); }
        }

        public int TotalCount
        {
            get { return _totalCount; }
            private set { SetProperty(ref _totalCount, value); }
        }

        public string FilteredNotice
        {
            get
            {
                return _filteredCount > 0
                    ? "已过滤 " + _filteredCount + " 条付费 / 需登录 / 试听内容。"
                    : string.Empty;
            }
        }

        public string StatusText
        {
            get { return _statusText; }
            private set { SetProperty(ref _statusText, value); }
        }

        public bool IsBusy
        {
            get { return _isBusy; }
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    OnPropertyChanged(nameof(CanPrev));
                    OnPropertyChanged(nameof(CanNext));
                }
            }
        }

        public void RefreshSources()
        {
            _dispatcher.InvokeAsync(() =>
            {
                _sources.Clear();
                foreach (PluginDescriptor p in _plugins.Plugins)
                {
                    if (p.State != PluginState.Enabled) continue;
                    if (p.Capabilities == null || !p.Capabilities.Any(IsSearchCapability)) continue;
                    bool selected = !_allSources && _config != null &&
                        _config.SelectedPluginIds != null && _config.SelectedPluginIds.Contains(p.Id);
                    _sources.Add(new SourceOptionViewModel(p.Id, p.Name ?? p.Id, selected, OnSourceChanged));
                }
                OnPropertyChanged(nameof(SourcesSummary));
            });
        }

        private void OnSourceChanged()
        {
            // Any individual source toggle means "not all sources" and must be persisted.
            if (_allSources)
            {
                _allSources = false;
                OnPropertyChanged(nameof(AllSources));
            }
            SyncSelectedPluginIds();
            OnPropertyChanged(nameof(SourcesSummary));
        }

        private void SyncSelectedPluginIds()
        {
            if (_config == null) return;
            _config.SelectedPluginIds.Clear();
            if (!_allSources)
                foreach (SourceOptionViewModel s in _sources)
                    if (s.IsSelected) _config.SelectedPluginIds.Add(s.Id);
        }

        private static bool IsSearchCapability(string capability)
        {
            return string.Equals(capability, "search", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(capability, "Search", StringComparison.Ordinal);
        }

        private void OnStateChanged(object sender, OnlineSearchStateChangedEventArgs e)
        {
            _dispatcher.InvokeAsync(() =>
            {
                switch (e.Kind)
                {
                    case OnlineSearchStates.Searching:
                        StatusText = "正在搜索…";
                        break;
                    case OnlineSearchStates.Completed:
                        StatusText = "搜索完成。";
                        break;
                    case OnlineSearchStates.Failed:
                        StatusText = "搜索失败。";
                        if (!string.IsNullOrWhiteSpace(e.Message))
                            _showError?.Invoke("搜索失败", e.Message);
                        break;
                    case OnlineSearchStates.CacheCleared:
                        StatusText = "缓存已清空。";
                        break;
                    case OnlineSearchStates.PluginChanged:
                        RefreshSources();
                        break;
                    default:
                        if (!string.IsNullOrWhiteSpace(e.Message)) StatusText = e.Message;
                        break;
                }
            });
        }

        public async void Search()
        {
            if (!_ensureCompliance(ComplianceFeature.Online))
            {
                StatusText = "请先确认合规声明后再搜索。";
                return;
            }
            if (string.IsNullOrWhiteSpace(_keyword))
            {
                _showError?.Invoke("无法搜索", "请输入搜索关键词。");
                return;
            }
            await SearchPageAsync(1);
        }

        public async void NextPage()
        {
            if (!CanNext) return;
            await SearchPageAsync(_page + 1);
        }

        public async void PrevPage()
        {
            if (!CanPrev) return;
            await SearchPageAsync(_page - 1);
        }

        private async Task SearchPageAsync(int targetPage)
        {
            CancelPending();
            _cts = new CancellationTokenSource();
            IsBusy = true;
            StatusText = "正在搜索…";
            try
            {
                OnlineSearchPage result = await _search.SearchAsync(_keyword.Trim(), targetPage, _cts.Token);
                if (result == null)
                {
                    StatusText = "搜索未返回结果。";
                    return;
                }

                await _dispatcher.InvokeAsync(() =>
                {
                    _items.Clear();
                    foreach (SearchResultItem item in result.Items ?? Array.Empty<SearchResultItem>())
                        _items.Add(new SearchResultItemViewModel(item, _covers));
                    Page = result.Page;
                    _hasMore = result.HasMore;
                    FilteredCount = result.FilteredPaywallCount;
                    TotalCount = result.TotalCount;
                    StatusText = _items.Count == 0 ? "没有找到匹配的结果。" : "共找到 " + TotalCount + " 条结果。";
                    OnPropertyChanged(nameof(CanNext));
                    OnPropertyChanged(nameof(CanPrev));
                });

                // Load covers asynchronously; failures are handled per card.
                CancellationToken token = _cts.Token;
                foreach (SearchResultItemViewModel card in _items.ToList())
                    await card.LoadCoverAsync(token);
            }
            catch (OperationCanceledException)
            {
                StatusText = "已取消搜索。";
            }
            catch (Exception ex)
            {
                StatusText = "搜索失败。";
                _showError?.Invoke("搜索失败", Friendly(ex));
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async void Play(SearchResultItemViewModel item)
        {
            if (item == null || item.Model == null) return;
            if (!_ensureCompliance(ComplianceFeature.Online)) return;
            if (!item.IsPlayable)
            {
                _showError?.Invoke("无法播放", "该结果不可播放：" + item.PlayableText);
                return;
            }
            try
            {
                StatusText = "正在准备播放…";
                PlayLaunchResult result = await _search.PlayResultAsync(item.Model, CancellationToken.None);
                StatusText = string.IsNullOrWhiteSpace(result.Message) ? "已开始播放。" : result.Message;
            }
            catch (Exception ex)
            {
                StatusText = "播放失败。";
                _showError?.Invoke("播放失败", Friendly(ex));
            }
        }

        public async void Download(SearchResultItemViewModel item)
        {
            if (item == null || item.Model == null) return;
            if (!_ensureCompliance(ComplianceFeature.Download)) return;
            try
            {
                string target = _config == null ? string.Empty : _config.DownloadDirectory;
                await _search.DownloadResultAsync(item.Model, target, CancellationToken.None);
                _showInfo?.Invoke("已加入下载队列。");
            }
            catch (Exception ex)
            {
                _showError?.Invoke("下载失败", Friendly(ex));
            }
        }

        public void Cancel()
        {
            CancelPending();
            _search.Cancel();
            StatusText = "已取消。";
        }

        public void ClearCache()
        {
            try
            {
                _search.ClearCache();
                _covers.Clear();
                StatusText = "缓存已清空。";
            }
            catch (Exception ex)
            {
                _showError?.Invoke("清空缓存失败", Friendly(ex));
            }
        }

        private void CancelPending()
        {
            if (_cts == null) return;
            _cts.Cancel();
            _cts.Dispose();
            _cts = null;
        }

        private static string Friendly(Exception ex)
        {
            if (ex is NetworkGatewayException) return "网络请求未能完成，请检查链接与网络后重试。";
            if (ex is OperationCanceledException) return "操作已取消。";
            if (ex is System.IO.IOException) return "文件读写失败，请检查相关目录。";
            if (ex is ArgumentException) return "关键词或参数无效，请重试。";
            return "操作未能完成，请稍后重试。";
        }
    }
}

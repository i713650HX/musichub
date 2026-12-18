using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using MusicPlayer.App.Views;
using MusicPlayer.Core;

namespace MusicPlayer.App.ViewModels
{
    // Application shell: owns navigation, content-page switching and the global search bar.
    // The player view model is exposed as Player so the bottom transport bar keeps its
    // v2 bindings unchanged (its DataContext is bound to Player in the view).
    public sealed class ShellViewModel : INotifyPropertyChanged
    {
        private readonly Dictionary<string, object> _pages;
        private object _currentContent;
        private string _currentPage;
        private string _previousPage;
        private string _globalKeyword = string.Empty;
        private readonly SearchViewModel _search;
        private readonly DiscoveryPanel _ranking;
        private readonly DiscoveryPanel _playlists;
        private readonly LibraryPanel _library;
        private readonly HomePanel _home;

        public ShellViewModel(
            MainViewModel player,
            Func<ComplianceFeature, bool> ensureCompliance,
            Action<string, string> showError,
            Action<string> showInfo,
            Func<string, string, bool> confirm)
        {
            Player = player;
            Action<string> navigate = Navigate;
            Func<string, string, bool> confirmAction = confirm;

            var library = new LibraryPanel(player);
            var homeVm = new HomeViewModel(App.OnlineSearch, App.Covers, App.PluginManager,
                ensureCompliance, showError);
            var home = new HomePanel(navigate, homeVm);
            var nowPlaying = new NowPlayingPanel(player);
            nowPlaying.BackRequested += (_, __) => BackFromNowPlaying();

            var pluginsVm = new PluginsViewModel(App.PluginManager, App.Network, ensureCompliance, showError, showInfo);
            var onlineVm = new OnlineViewModel(App.Online, App.Downloads, App.Config, ensureCompliance, showError, showInfo);
            var downloadsVm = new DownloadViewModel(App.Downloads, App.Config, ensureCompliance, showError, showInfo);
            var transcodesVm = new TranscodeViewModel(App.Transcodes, App.Ffmpeg, App.Config, showError, showInfo, confirmAction);
            _search = new SearchViewModel(App.OnlineSearch, App.Covers, App.PluginManager, App.Config,
                ensureCompliance, showError, showInfo);

            var plugins = new PluginsPanel { DataContext = pluginsVm };
            var online = new OnlinePanel { DataContext = onlineVm };
            var downloads = new DownloadPanel { DataContext = downloadsVm };
            var transcodes = new TranscodePanel { DataContext = transcodesVm };
            var searchPanel = new SearchPanel { DataContext = _search };
            var rankingVm = new DiscoveryViewModel(App.PluginManager, App.OnlineSearch, App.Covers,
                ensureCompliance, showError, "排行榜", "ranking");
            var playlistsVm = new DiscoveryViewModel(App.PluginManager, App.OnlineSearch, App.Covers,
                ensureCompliance, showError, "热门歌单", "popular");
            var ranking = new DiscoveryPanel { DataContext = rankingVm };
            var playlists = new DiscoveryPanel { DataContext = playlistsVm };
            ranking.OpenPluginsRequested += (_, __) => Navigate("Plugins");
            playlists.OpenPluginsRequested += (_, __) => Navigate("Plugins");
            _ranking = ranking;
            _playlists = playlists;
            _library = library;
            _home = home;

            _pages = new Dictionary<string, object>
            {
                { "Home", home },
                { "Search", searchPanel },
                { "Library", library },
                { "Downloads", downloads },
                { "Transcodes", transcodes },
                { "Plugins", plugins },
                { "Online", online },
                { "NowPlaying", nowPlaying },
                { "Ranking", ranking },
                { "Playlists", playlists }
            };

            Navigate("Home");
        }

        public MainViewModel Player { get; private set; }
        public SearchViewModel Search { get { return _search; } }

        public object CurrentContent
        {
            get { return _currentContent; }
            private set { SetProperty(ref _currentContent, value); }
        }

        public string CurrentPage
        {
            get { return _currentPage; }
            private set { SetProperty(ref _currentPage, value); }
        }

        public string GlobalKeyword
        {
            get { return _globalKeyword; }
            set { SetProperty(ref _globalKeyword, value); }
        }

        public void Navigate(string page)
        {
            object target;
            if (string.IsNullOrWhiteSpace(page) || !_pages.TryGetValue(page, out target)) return;
            if (page != "NowPlaying") _previousPage = page;
            CurrentPage = page;
            CurrentContent = target;

            if (page == "Search") _search.RefreshSources();
            if (page == "Home") _home.OnShow();
            if (page == "Ranking") ((DiscoveryViewModel)_ranking.DataContext).OnShow();
            if (page == "Playlists") ((DiscoveryViewModel)_playlists.DataContext).OnShow();
        }

        // Library-backed entries: all tracks, favourites only (I like / collection),
        // or recent-by-order. No new data model is required.
        public void NavigateLibrary(bool favoritesOnly)
        {
            _library.ApplyFavoritesFilter(favoritesOnly);
            Navigate("Library");
        }

        public void OpenNowPlaying()
        {
            if (_currentPage == "NowPlaying") return;
            _previousPage = _currentPage;
            Navigate("NowPlaying");
        }

        public void BackFromNowPlaying()
        {
            Navigate(string.IsNullOrWhiteSpace(_previousPage) ? "Home" : _previousPage);
        }

        // Global search: set keyword, run search, then switch to the results page.
        public void GlobalSearch()
        {
            if (string.IsNullOrWhiteSpace(GlobalKeyword))
            {
                App.ShowError("请输入搜索关键词。");
                return;
            }
            _search.Keyword = GlobalKeyword;
            _search.Search();
            Navigate("Search");
        }

        // Called by the view when a result should play; opens the now-playing page.
        public void PlayResultAndShow(SearchResultItemViewModel item)
        {
            _search.Play(item);
            OpenNowPlaying();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void SetProperty<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

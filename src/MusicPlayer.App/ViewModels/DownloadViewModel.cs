using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using MusicPlayer.App.Views;
using MusicPlayer.Core;

namespace MusicPlayer.App.ViewModels
{
    public sealed class DownloadViewModel : ViewModelBase
    {
        private readonly IDownloadService _downloads;
        private readonly AppConfig _config;
        private readonly Func<ComplianceFeature, bool> _ensureCompliance;
        private readonly Action<string, string> _showError;
        private readonly Action<string> _showInfo;
        private readonly Dispatcher _dispatcher;
        private readonly ObservableCollection<DownloadJobViewModel> _items;

        private string _batchText = string.Empty;

        public DownloadViewModel(
            IDownloadService downloads,
            AppConfig config,
            Func<ComplianceFeature, bool> ensureCompliance,
            Action<string, string> showError,
            Action<string> showInfo)
        {
            _downloads = downloads;
            _config = config;
            _ensureCompliance = ensureCompliance;
            _showError = showError;
            _showInfo = showInfo;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _items = new ObservableCollection<DownloadJobViewModel>();

            _downloads.JobChanged += OnJobChanged;
            Reload();
        }

        public ObservableCollection<DownloadJobViewModel> Items { get { return _items; } }
        public string ComplianceNoticeText { get { return ComplianceNotice.Statement; } }

        public string BatchText
        {
            get { return _batchText; }
            set { SetProperty(ref _batchText, value); }
        }

        private void OnJobChanged(object sender, DownloadJobChangedEventArgs e)
        {
            // Core may raise from a background thread.
            _dispatcher.InvokeAsync(() =>
            {
                DownloadJobViewModel vm = _items.FirstOrDefault(j => j.Id == e.JobId);
                if (e.Kind == ChangeKind.Removed || e.Snapshot == null)
                {
                    if (vm != null) _items.Remove(vm);
                    return;
                }
                if (vm == null) _items.Insert(0, new DownloadJobViewModel(e.Snapshot));
                else vm.Refresh(e.Snapshot);
            });
        }

        public void Reload()
        {
            _dispatcher.InvokeAsync(() =>
            {
                _items.Clear();
                foreach (DownloadJob job in _downloads.Jobs)
                    _items.Add(new DownloadJobViewModel(job));
            });
        }

        public void Pause(DownloadJobViewModel item)
        {
            if (item == null) return;
            try { _downloads.Pause(item.Id); }
            catch (Exception ex) { _showError?.Invoke("暂停失败", Friendly(ex)); }
        }

        public void Resume(DownloadJobViewModel item)
        {
            if (item == null) return;
            try { _downloads.Resume(item.Id); }
            catch (Exception ex) { _showError?.Invoke("继续失败", Friendly(ex)); }
        }

        public void Cancel(DownloadJobViewModel item)
        {
            if (item == null) return;
            try { _downloads.Cancel(item.Id); }
            catch (Exception ex) { _showError?.Invoke("取消失败", Friendly(ex)); }
        }

        public void Retry(DownloadJobViewModel item)
        {
            if (item == null) return;
            try { _downloads.Retry(item.Id); }
            catch (Exception ex) { _showError?.Invoke("重试失败", Friendly(ex)); }
        }

        public async void EnqueueBatch()
        {
            if (!EnsureReady()) return;
            List<string> urls = (_batchText ?? string.Empty)
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(IsHttpUrl)
                .ToList();
            if (urls.Count == 0)
            {
                _showError?.Invoke("没有有效链接", "请粘贴以 http:// 或 https:// 开头的直链，每行一个。");
                return;
            }

            try
            {
                var options = new DownloadOptions
                {
                    SpeedLimitBytesPerSec = _config == null ? 0L : _config.SpeedLimitBytesPerSec
                };
                string target = _config == null ? string.Empty : _config.DownloadDirectory;
                foreach (string url in urls)
                    await _downloads.EnqueueAsync(url, target, options, CancellationToken.None);
                _batchText = string.Empty;
                OnPropertyChanged(nameof(BatchText));
                _showInfo?.Invoke("已将 " + urls.Count + " 个链接加入下载队列。");
            }
            catch (Exception ex)
            {
                _showError?.Invoke("加入下载队列失败", Friendly(ex));
            }
        }

        private static bool IsHttpUrl(string s)
        {
            return s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   s.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        private bool EnsureReady()
        {
            return _ensureCompliance != null && _ensureCompliance(ComplianceFeature.Download);
        }

        private static string Friendly(Exception ex)
        {
            if (ex is NetworkGatewayException) return "网络请求未能完成，请检查链接与网络后重试。";
            if (ex is System.IO.IOException) return "文件读写失败，请检查下载目录。";
            if (ex is ArgumentException) return "链接或参数无效，请重试。";
            return "操作未能完成，请稍后重试。";
        }
    }
}

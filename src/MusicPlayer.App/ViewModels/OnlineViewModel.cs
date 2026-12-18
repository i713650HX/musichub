using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using MusicPlayer.App.Views;
using MusicPlayer.Core;

namespace MusicPlayer.App.ViewModels
{
    public sealed class OnlineViewModel : ViewModelBase
    {
        private readonly IOnlinePlaybackService _online;
        private readonly IDownloadService _downloads;
        private readonly AppConfig _config;
        private readonly Func<ComplianceFeature, bool> _ensureCompliance;
        private readonly Action<string, string> _showError;
        private readonly Action<string> _showInfo;
        private readonly Dispatcher _dispatcher;
        private CancellationTokenSource _playCts;

        private string _url = string.Empty;
        private string _statusText = string.Empty;
        private bool _busy;

        public OnlineViewModel(
            IOnlinePlaybackService online,
            IDownloadService downloads,
            AppConfig config,
            Func<ComplianceFeature, bool> ensureCompliance,
            Action<string, string> showError,
            Action<string> showInfo)
        {
            _online = online;
            _downloads = downloads;
            _config = config;
            _ensureCompliance = ensureCompliance;
            _showError = showError;
            _showInfo = showInfo;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _online.BufferProgress += OnBufferProgress;
        }

        public string Url
        {
            get { return _url; }
            set { SetProperty(ref _url, value); }
        }

        public string StatusText
        {
            get { return _statusText; }
            private set { SetProperty(ref _statusText, value); }
        }

        public bool Busy
        {
            get { return _busy; }
            private set { SetProperty(ref _busy, value); }
        }

        public string ComplianceNoticeText { get { return ComplianceNotice.Statement; } }

        private void OnBufferProgress(object sender, OnlineBufferProgressEventArgs e)
        {
            _dispatcher.InvokeAsync(() =>
            {
                DownloadProgress p = e.Progress;
                if (p == null) return;
                switch (p.Kind)
                {
                    case DownloadProgressKind.Probe:
                        StatusText = "正在探测链接…";
                        break;
                    case DownloadProgressKind.Downloading:
                        string percent = p.TotalBytes > 0
                            ? ((int)Math.Min(100d, (double)p.ReceivedBytes / p.TotalBytes * 100d)) + "%"
                            : string.Empty;
                        StatusText = "正在缓冲 " + percent;
                        break;
                    case DownloadProgressKind.Retrying:
                        StatusText = "缓冲重试中…";
                        break;
                    case DownloadProgressKind.Completed:
                        StatusText = "缓冲完成。";
                        break;
                    case DownloadProgressKind.Failed:
                        StatusText = "缓冲失败。";
                        break;
                    default:
                        if (!string.IsNullOrWhiteSpace(p.Message)) StatusText = p.Message;
                        break;
                }
            });
        }

        private bool ValidateUrl()
        {
            string url = (_url ?? string.Empty).Trim();
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                _showError?.Invoke("链接无效", "请输入以 http:// 或 https:// 开头的音频直链。");
                return false;
            }
            if (url.Contains(" "))
            {
                _showError?.Invoke("链接无效", "链接中不能包含空格。");
                return false;
            }
            return true;
        }

        public async void Play()
        {
            if (!EnsureReady() || !ValidateUrl()) return;
            if (Busy) return;
            try
            {
                Busy = true;
                StatusText = "正在准备播放…";
                _playCts = new CancellationTokenSource();
                string trackId = await _online.PlayUrlAsync(_url.Trim(), _playCts.Token);
                StatusText = string.IsNullOrWhiteSpace(trackId) ? "已提交播放请求。" : "已开始播放。";
            }
            catch (OperationCanceledException)
            {
                StatusText = "已取消。";
            }
            catch (Exception ex)
            {
                StatusText = "播放失败。";
                _showError?.Invoke("在线播放失败", Friendly(ex));
            }
            finally
            {
                Busy = false;
            }
        }

        public async void Download()
        {
            if (!EnsureReady() || !ValidateUrl()) return;
            try
            {
                var options = new DownloadOptions
                {
                    SpeedLimitBytesPerSec = _config == null ? 0L : _config.SpeedLimitBytesPerSec
                };
                string target = _config == null ? string.Empty : _config.DownloadDirectory;
                await _downloads.EnqueueAsync(_url.Trim(), target, options, CancellationToken.None);
                _showInfo?.Invoke("已加入下载队列。");
            }
            catch (Exception ex)
            {
                _showError?.Invoke("加入下载队列失败", Friendly(ex));
            }
        }

        public void CancelPending()
        {
            if (_playCts != null)
            {
                _playCts.Cancel();
                _showInfo?.Invoke("已取消待处理的在线播放请求。");
            }
            _online.CancelPending();
        }

        private bool EnsureReady()
        {
            return _ensureCompliance != null && _ensureCompliance(ComplianceFeature.Online);
        }

        private static string Friendly(Exception ex)
        {
            if (ex is NetworkGatewayException)
                return "网络请求未能完成，请检查链接与网络后重试。";
            if (ex is System.IO.IOException) return "文件读写失败，请检查下载目录。";
            if (ex is OperationCanceledException) return "操作已取消。";
            if (ex is ArgumentException) return "链接或参数无效，请重试。";
            return "操作未能完成，请稍后重试。";
        }
    }
}

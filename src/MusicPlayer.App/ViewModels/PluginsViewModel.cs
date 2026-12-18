using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using MusicPlayer.App.Views;
using MusicPlayer.Core;

namespace MusicPlayer.App.ViewModels
{
    public sealed class PluginsViewModel : ViewModelBase
    {
        private readonly IPluginManager _plugins;
        private readonly INetworkGateway _network;
        private readonly Func<ComplianceFeature, bool> _ensureCompliance;
        private readonly Action<string, string> _showError;
        private readonly Action<string> _showInfo;
        private readonly Dispatcher _dispatcher;
        private readonly ObservableCollection<PluginViewModel> _items;
        private bool _installingFromUrl;
        private string _installUrlStatus = "";

        public PluginsViewModel(
            IPluginManager plugins,
            INetworkGateway network,
            Func<ComplianceFeature, bool> ensureCompliance,
            Action<string, string> showError,
            Action<string> showInfo)
        {
            _plugins = plugins;
            _network = network;
            _ensureCompliance = ensureCompliance;
            _showError = showError;
            _showInfo = showInfo;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _items = new ObservableCollection<PluginViewModel>();

            _plugins.StateChanged += OnPluginStateChanged;
            Reload();
        }

        public ObservableCollection<PluginViewModel> Items { get { return _items; } }
        public string ComplianceNoticeText { get { return ComplianceNotice.Statement; } }

        private void OnPluginStateChanged(object sender, PluginStateChangedEventArgs e)
        {
            // Core may raise from a background thread.
            _dispatcher.InvokeAsync(() =>
            {
                PluginViewModel vm = _items.FirstOrDefault(p => p.Id == e.PluginId);
                PluginDescriptor descriptor = _plugins.Plugins.FirstOrDefault(p => p.Id == e.PluginId);
                if (descriptor == null) { Reload(); return; }
                if (vm == null) { _items.Add(new PluginViewModel(descriptor)); return; }
                vm.Refresh(descriptor);
                if (descriptor.State == PluginState.Failed && !string.IsNullOrWhiteSpace(e.Reason))
                    _showError?.Invoke("插件启用失败", e.Reason);
            });
        }

        public void Reload()
        {
            _dispatcher.InvokeAsync(() =>
            {
                _items.Clear();
                foreach (PluginDescriptor p in _plugins.Plugins)
                    _items.Add(new PluginViewModel(p));
            });
        }

        public bool EnsureReady()
        {
            return _ensureCompliance != null && _ensureCompliance(ComplianceFeature.Plugin);
        }

        public bool InstallingFromUrl
        {
            get { return _installingFromUrl; }
            private set { _installingFromUrl = value; OnPropertyChanged(); }
        }

        public string InstallUrlStatus
        {
            get { return _installUrlStatus; }
            private set { _installUrlStatus = value; OnPropertyChanged(); }
        }

        // Network install: download a plug-in DLL from a URL, then run
        // the exact same IL scan + manifest validation as a local install. The download
        // goes through the host gateway; plug-in code never touches the network itself.
        public async void InstallFromUrl(string url)
        {
            if (_installingFromUrl) { InstallUrlStatus = "正在安装，请稍候…"; return; }
            if (string.IsNullOrWhiteSpace(url))
            {
                InstallUrlStatus = "请输入插件 DLL 的网址。";
                return;
            }
            if (!EnsureReady()) return;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                InstallUrlStatus = "网址无效，仅支持 http/https。";
                return;
            }

            InstallingFromUrl = true;
            InstallUrlStatus = "正在下载插件…";
            try
            {
                var request = new MusicPlayer.PluginAbstractions.FetchRequest
                {
                    Url = url.Trim(),
                    Method = "GET",
                    MaxBytes = 32L * 1024L * 1024L,
                    TimeoutSeconds = 60
                };
                string[] allowed = new[] { uri.Host };
                var fetched = await _network.FetchAsync(request, allowed, CancellationToken.None)
                    .ConfigureAwait(true);
                if (fetched.Bytes == null || fetched.Bytes.Length == 0)
                {
                    InstallUrlStatus = "下载内容为空。";
                    return;
                }

                string dir = System.IO.Path.Combine(
                    System.IO.Path.GetDirectoryName(typeof(App).Assembly.Location) ?? AppContext.BaseDirectory,
                    "plugins");
                System.IO.Directory.CreateDirectory(dir);
                string name = System.IO.Path.GetFileName(uri.AbsolutePath);
                if (string.IsNullOrWhiteSpace(name) ||
                    !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) name = "downloaded-plugin.dll";
                string path = System.IO.Path.Combine(dir, Guid.NewGuid().ToString("N") + "-" + name);
                await System.IO.File.WriteAllBytesAsync(path, fetched.Bytes).ConfigureAwait(true);

                var result = await _plugins.InstallAsync(path, CancellationToken.None).ConfigureAwait(true);
                if (result.Success)
                {
                    InstallUrlStatus = "安装成功：" + result.PluginId;
                    _showInfo?.Invoke("插件已安装（默认禁用，请勾选启用）。");
                    Reload();
                }
                else
                {
                    InstallUrlStatus = "安装失败：" + result.Message;
                    try { System.IO.File.Delete(path); } catch (Exception) { /* ignore */ }
                }
            }
            catch (Exception ex)
            {
                InstallUrlStatus = "下载失败：" + ex.Message;
                _showError?.Invoke("网络安装失败", ex.Message);
            }
            finally
            {
                InstallingFromUrl = false;
            }
        }

        public async void Install()
        {
            if (!EnsureReady()) return;
            var dialog = new OpenFileDialog
            {
                Title = "选择插件 DLL",
                Filter = "插件文件|*.dll|所有文件|*.*",
                Multiselect = false
            };
            if (dialog.ShowDialog() != true) return;

            try
            {
                PluginInstallResult result = await _plugins.InstallAsync(dialog.FileName, CancellationToken.None);
                if (result == null || !result.Success)
                {
                    string message = result == null || string.IsNullOrWhiteSpace(result.Message)
                        ? "安装未成功，请检查 DLL 是否为合规音源插件。"
                        : result.Message;
                    _showError?.Invoke("插件安装失败", message);
                    return;
                }
                Reload();
                _showInfo?.Invoke("插件安装成功。");
            }
            catch (Exception ex)
            {
                _showError?.Invoke("插件安装失败", Friendly(ex));
            }
        }

        public void Uninstall(PluginViewModel item)
        {
            if (item == null || !EnsureReady()) return;
            try
            {
                if (!_plugins.Uninstall(item.Id))
                    _showError?.Invoke("卸载失败", "该插件无法卸载，请检查是否已禁用或正在使用。");
                else
                    Reload();
            }
            catch (Exception ex)
            {
                _showError?.Invoke("卸载失败", Friendly(ex));
            }
        }

        public async void Enable(PluginViewModel item)
        {
            if (item == null || !EnsureReady()) return;
            try
            {
                item.Busy = true;
                await _plugins.EnableAsync(item.Id, CancellationToken.None);
                Reload();
            }
            catch (Exception ex)
            {
                _showError?.Invoke("插件启用失败", Friendly(ex));
            }
            finally
            {
                item.Busy = false;
            }
        }

        public void Disable(PluginViewModel item)
        {
            if (item == null) return;
            try
            {
                _plugins.Disable(item.Id, "用户手动禁用");
                Reload();
            }
            catch (Exception ex)
            {
                _showError?.Invoke("插件禁用失败", Friendly(ex));
            }
        }

        private static string Friendly(Exception ex)
        {
            if (ex is System.IO.IOException) return "文件读写失败，请检查文件是否被占用或已损坏。";
            if (ex is UnauthorizedAccessException) return "没有访问权限，请检查文件所在位置。";
            if (ex is InvalidOperationException) return "当前操作无法完成，请稍后重试。";
            return "操作未能完成，请稍后重试。";
        }
    }
}

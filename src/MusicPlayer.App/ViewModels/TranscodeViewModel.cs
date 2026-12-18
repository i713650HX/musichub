using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using MusicPlayer.App.Views;
using MusicPlayer.Core;

namespace MusicPlayer.App.ViewModels
{
    public sealed class TranscodeViewModel : ViewModelBase
    {
        private readonly ITranscodeService _transcodes;
        private readonly IFFmpegRuntime _ffmpeg;
        private readonly AppConfig _config;
        private readonly Action<string, string> _showError;
        private readonly Action<string> _showInfo;
        private readonly Func<string, string, bool> _confirm;
        private readonly Dispatcher _dispatcher;
        private readonly ObservableCollection<TranscodeJobViewModel> _items;
        private readonly List<string> _formats;

        private string _selectedFormat = "mp3";
        private TranscodePreset _selectedPreset;
        private string _outputDirectory = string.Empty;
        private string _namingTemplate = "{title}";
        private bool _deleteSourceOnSuccess;

        public TranscodeViewModel(
            ITranscodeService transcodes,
            IFFmpegRuntime ffmpeg,
            AppConfig config,
            Action<string, string> showError,
            Action<string> showInfo,
            Func<string, string, bool> confirm)
        {
            _transcodes = transcodes;
            _ffmpeg = ffmpeg;
            _config = config;
            _showError = showError;
            _showInfo = showInfo;
            _confirm = confirm;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _items = new ObservableCollection<TranscodeJobViewModel>();

            _formats = new List<string> { "mp3", "flac", "wav", "m4a", "aac", "ogg" };
            _outputDirectory = config == null ? string.Empty : (config.TranscodeOutputDirectory ?? string.Empty);

            _transcodes.JobChanged += OnJobChanged;
            Reload();
        }

        public ObservableCollection<TranscodeJobViewModel> Items { get { return _items; } }
        public IReadOnlyList<string> Formats { get { return _formats; } }
        public IReadOnlyList<TranscodePreset> Presets { get { return _transcodes.Presets; } }
        public string ComplianceNoticeText { get { return ComplianceNotice.Statement; } }
        public string NamingHint { get { return "可用变量：{title} {artist} {album} {index} {date}"; } }

        public string SelectedFormat
        {
            get { return _selectedFormat; }
            set { SetProperty(ref _selectedFormat, value); }
        }

        public TranscodePreset SelectedPreset
        {
            get { return _selectedPreset; }
            set
            {
                if (SetProperty(ref _selectedPreset, value) && value != null)
                {
                    if (!string.IsNullOrWhiteSpace(value.OutputFormat)) SelectedFormat = value.OutputFormat;
                    if (!string.IsNullOrWhiteSpace(value.NamingTemplate)) NamingTemplate = value.NamingTemplate;
                }
            }
        }

        public string OutputDirectory
        {
            get { return _outputDirectory; }
            set { SetProperty(ref _outputDirectory, value); }
        }

        public string NamingTemplate
        {
            get { return _namingTemplate; }
            set { SetProperty(ref _namingTemplate, value); }
        }

        // Default OFF. Toggling ON requires a second confirmation in the view.
        public bool DeleteSourceOnSuccess
        {
            get { return _deleteSourceOnSuccess; }
            set { SetProperty(ref _deleteSourceOnSuccess, value); }
        }

        private void OnJobChanged(object sender, TranscodeJobChangedEventArgs e)
        {
            // Core may raise from a background thread.
            _dispatcher.InvokeAsync(() =>
            {
                TranscodeJobViewModel vm = _items.FirstOrDefault(j => j.Id == e.JobId);
                if (e.Kind == ChangeKind.Removed || e.Snapshot == null)
                {
                    if (vm != null) _items.Remove(vm);
                    return;
                }
                if (vm == null) _items.Insert(0, new TranscodeJobViewModel(e.Snapshot));
                else vm.Refresh(e.Snapshot);
            });
        }

        public void Reload()
        {
            _dispatcher.InvokeAsync(() =>
            {
                _items.Clear();
                foreach (TranscodeJob job in _transcodes.Jobs)
                    _items.Add(new TranscodeJobViewModel(job));
            });
        }

        public void ChooseOutputDirectory()
        {
            var dialog = new OpenFolderDialog { Title = "选择转码输出目录" };
            if (!string.IsNullOrWhiteSpace(_outputDirectory) && Directory.Exists(_outputDirectory))
                dialog.InitialDirectory = _outputDirectory;
            if (dialog.ShowDialog() == true)
                OutputDirectory = dialog.FolderName;
        }

        public async void AddAndStart()
        {
            if (!EnsureFfmpeg()) return;

            var dialog = new OpenFileDialog
            {
                Title = "选择要转码的音频或视频文件",
                Multiselect = true,
                Filter = "媒体文件|*.mp3;*.wav;*.flac;*.ogg;*.oga;*.m4a;*.aac;*.mp4;*.mkv;*.mov;*.avi;*.flv;*.webm|所有文件|*.*"
            };
            if (dialog.ShowDialog() != true) return;
            string[] files = dialog.FileNames;
            if (files == null || files.Length == 0) return;

            if (_deleteSourceOnSuccess)
            {
                bool ok = _confirm != null && _confirm(
                    "确认删除源文件",
                    "转码成功后将删除原始文件，此操作不可撤销。确定继续吗？");
                if (!ok) return;
            }

            int index = 0;
            int succeeded = 0;
            foreach (string file in files)
            {
                index++;
                try
                {
                    var options = new TranscodeOptions
                    {
                        PresetId = _selectedPreset == null ? string.Empty : _selectedPreset.Id,
                        OutputFormat = _selectedFormat,
                        OutputDirectory = _outputDirectory ?? string.Empty,
                        NamingTemplate = string.IsNullOrWhiteSpace(_namingTemplate) ? "{title}" : _namingTemplate,
                        Index = index,
                        DeleteSourceOnSuccess = _deleteSourceOnSuccess
                    };
                    await _transcodes.EnqueueAsync(file, options, CancellationToken.None);
                    succeeded++;
                }
                catch (Exception ex)
                {
                    // One file failing must not abort the batch.
                    _showError?.Invoke("加入转码队列失败", Path.GetFileName(file) + "：" + Friendly(ex));
                }
            }
            if (succeeded > 0)
                _showInfo?.Invoke("已将 " + succeeded + " 个文件加入转码队列。");
        }

        public void Cancel(TranscodeJobViewModel item)
        {
            if (item == null) return;
            try { _transcodes.Cancel(item.Id); }
            catch (Exception ex) { _showError?.Invoke("取消失败", Friendly(ex)); }
        }

        private bool EnsureFfmpeg()
        {
            if (_ffmpeg == null || !_ffmpeg.IsAvailable)
            {
                _showError?.Invoke("无法转码", "未检测到可用的 FFmpeg 运行时，请检查安装或配置后重试。");
                return false;
            }
            return true;
        }

        private static string Friendly(Exception ex)
        {
            if (ex is System.IO.IOException) return "文件读写失败，请检查输出目录。";
            if (ex is UnauthorizedAccessException) return "没有访问权限，请检查文件所在位置。";
            if (ex is ArgumentException) return "参数无效，请检查格式与预设设置。";
            if (ex is InvalidOperationException) return "当前操作无法完成，请稍后重试。";
            return "操作未能完成，请稍后重试。";
        }
    }
}

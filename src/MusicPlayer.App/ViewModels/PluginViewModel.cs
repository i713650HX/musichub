using MusicPlayer.Core;

namespace MusicPlayer.App.ViewModels
{
    public sealed class PluginViewModel : ViewModelBase
    {
        private PluginDescriptor _model;
        private bool _busy;

        public PluginViewModel(PluginDescriptor model)
        {
            _model = model;
        }

        public void Refresh(PluginDescriptor model)
        {
            _model = model;
            OnPropertyChanged(null);
        }

        public string Id { get { return _model == null ? string.Empty : _model.Id; } }
        public string Name { get { return _model == null ? string.Empty : _model.Name; } }
        public string Author { get { return _model == null ? string.Empty : _model.Author; } }
        public string Version { get { return _model == null ? string.Empty : _model.Version; } }

        public string SourceTypeText
        {
            get
            {
                if (_model == null) return string.Empty;
                switch (_model.SourceType)
                {
                    case "UserOwned": return "用户自有";
                    case "PublicDomain": return "公共领域";
                    case "CreativeCommons": return "CC 授权";
                    case "UserProvidedUrl": return "用户提供链接";
                    default: return string.IsNullOrWhiteSpace(_model.SourceType) ? "未声明" : _model.SourceType;
                }
            }
        }

        public string AuthorizationStatement
        {
            get { return _model == null ? string.Empty : _model.AuthorizationStatement; }
        }

        public string AllowedHostsText
        {
            get
            {
                if (_model == null || _model.AllowedHosts == null || _model.AllowedHosts.Length == 0)
                    return "（无）";
                return string.Join("、", _model.AllowedHosts);
            }
        }

        public string StateText
        {
            get
            {
                if (_model == null) return string.Empty;
                switch (_model.State)
                {
                    case PluginState.Enabled: return "已启用";
                    case PluginState.Failed: return "启用失败";
                    default: return "已禁用";
                }
            }
        }

        public string DisabledReason { get { return _model == null ? string.Empty : _model.DisabledReason; } }

        public bool IsEnabledState { get { return _model != null && _model.State == PluginState.Enabled; } }

        public bool Busy
        {
            get { return _busy; }
            set { SetProperty(ref _busy, value); }
        }
    }
}

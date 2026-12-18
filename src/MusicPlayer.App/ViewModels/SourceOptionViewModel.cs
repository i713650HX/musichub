using System;

namespace MusicPlayer.App.ViewModels
{
    // A selectable search source in the top-bar source drop-down.
    public sealed class SourceOptionViewModel : ViewModelBase
    {
        private readonly Action _onChanged;
        private bool _isSelected;

        public SourceOptionViewModel(string id, string name, bool isSelected, Action onChanged)
        {
            Id = id;
            Name = name;
            _onChanged = onChanged;
            _isSelected = isSelected;
        }

        public string Id { get; private set; }
        public string Name { get; private set; }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (SetProperty(ref _isSelected, value)) _onChanged?.Invoke();
            }
        }
    }
}

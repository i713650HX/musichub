using System;
using System.Globalization;
using System.Windows.Data;

namespace MusicPlayer.App.Converters
{
    // Maps the v2 play/pause label to a Segoe MDL2 glyph so the transport bar
    // can use a compact icon button without changing the view model contract.
    public sealed class PlayTextToGlyphConverter : IValueConverter
    {
        private const string PlayGlyph = "\uE768";
        private const string PauseGlyph = "\uE769";

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Convert.ToString(value) == "暂停" ? PauseGlyph : PlayGlyph;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}

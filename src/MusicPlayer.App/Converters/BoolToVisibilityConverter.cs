using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace MusicPlayer.App.Converters
{
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool visible = value is bool b && b;
            bool invert = parameter is string s && string.Equals(s, "invert", StringComparison.OrdinalIgnoreCase);
            if (invert) visible = !visible;
            return visible ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}

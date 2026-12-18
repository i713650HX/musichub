using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace MusicPlayer.App.Converters
{
    public sealed class IntToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            int n = 0;
            if (value is int i) n = i;
            else if (value != null) int.TryParse(value.ToString(), out n);
            bool visible = n > 0;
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

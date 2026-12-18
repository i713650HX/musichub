using System;
using System.Windows;
using System.Windows.Media;

namespace MusicPlayer.App
{
    // Runtime theme switching without touching XAML: every style binds a SolidColorBrush
    // defined in Colors.xaml. Mutating those brush objects refreshes the whole UI.
    // Brand accent stays cyan-blue in both themes; only surfaces/text invert.
    public static class ThemeManager
    {
        public const string Light = "Light";
        public const string Dark = "Dark";

        private static string _current = Light;
        public static string Current
        {
            get { return _current; }
            private set { _current = value; }
        }

        public static event EventHandler ThemeChanged;

        private static SolidColorBrush B(string key)
        {
            return Application.Current.Resources[key] as SolidColorBrush
                ?? throw new InvalidOperationException("Missing brush: " + key);
        }

        private static void Set(string brushKey, string hex)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            SolidColorBrush brush = B(brushKey);   // mutate the shared brush; all StaticResource refs see it
            if (brush.Color != c) brush.Color = c;
        }

        public static void Apply(string mode)
        {
            bool dark = string.Equals(mode, Dark, StringComparison.OrdinalIgnoreCase);
            Current = dark ? Dark : Light;

            if (dark)
            {
                // NetEase-like deep gradient base; cyan-blue accent preserved.
                Set("BgBaseBrush", "#121318");
                Set("BgElevatedBrush", "#1A1C22");
                Set("CardBrush", "#22252C");
                Set("TextPrimaryBrush", "#ECEFF4");
                Set("TextSecondaryBrush", "#A0A6B0");
                Set("AccentBrush", "#0EA5C4");
                Set("DangerBrush", "#E05454");
                Set("CardBorderBrush", "#33373F");
                Set("SurfaceBrush", "#1E2127");
                Set("SurfaceAltBrush", "#262A31");
                Set("SubtleBrush", "#7C8695");
                Set("InfoBannerBg", "#182430");
                Set("InfoBannerBorder", "#2A3D52");
                Set("InfoBannerFg", "#9FB8CE");
                Set("HoverBrush", "#2E323A");
                Set("PressedBrush", "#3A3F48");
            }
            else
            {
                Set("BgBaseBrush", "#FFFFFF");
                Set("BgElevatedBrush", "#F7F9FA");
                Set("CardBrush", "#FFFFFF");
                Set("TextPrimaryBrush", "#1F2529");
                Set("TextSecondaryBrush", "#6B7680");
                Set("AccentBrush", "#0EA5C4");
                Set("DangerBrush", "#E05454");
                Set("CardBorderBrush", "#E6EBEE");
                Set("SurfaceBrush", "#F7F9FA");
                Set("SurfaceAltBrush", "#F1F4F6");
                Set("SubtleBrush", "#98A2AB");
                Set("InfoBannerBg", "#EFF9FC");
                Set("InfoBannerBorder", "#CBE7F0");
                Set("InfoBannerFg", "#3E7585");
                Set("HoverBrush", "#EDF2F5");
                Set("PressedBrush", "#E1E9EE");
            }

            // App.xaml legacy brushes
            if (Application.Current.Resources["SoftBorderBrush"] is SolidColorBrush soft)
                soft.Color = (Color)ColorConverter.ConvertFromString(dark ? "#33373F" : "#E6EBEE");
            if (Application.Current.Resources["MutedTextBrush"] is SolidColorBrush muted)
                muted.Color = (Color)ColorConverter.ConvertFromString(dark ? "#A0A6B0" : "#6B7680");

            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void Toggle()
        {
            Apply(Current == Dark ? Light : Dark);
        }
    }
}

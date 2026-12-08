using System.Windows;
using System.Windows.Media;

namespace DSAMVVM.MVVM.View.Resources
{
    /// <summary>
    /// Code-side access to the central palette in Theme/Colors. Use this instead of
    /// hex literals in C# so every colour is defined in one place.
    /// </summary>
    public static class ThemeColors
    {
        // Token keys (see Theme/Colors/Colors.UA.xaml)
        public const string StatusSuccess = "Brush.Status.Success.Icon";
        public const string StatusPending = "Brush.Status.Pending";
        public const string StatusError   = "Brush.Status.Error.Icon";
        public const string InfoLight     = "Brush.Info.Light";
        public const string Warning       = "Brush.Warning";

        public const string TaskbarOffCampus    = "Color.Taskbar.Badge.OffCampus";
        public const string TaskbarDisconnected = "Color.Taskbar.Badge.Disconnected";
        public const string TaskbarOutline      = "Color.Taskbar.Badge.Outline";

        /// <summary>Resolves a Brush token; returns a transparent brush if the theme isn't loaded.</summary>
        public static Brush Brush(string key)
            => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Transparent;

        /// <summary>Resolves a Color token; returns <paramref name="fallback"/> if the theme isn't loaded.</summary>
        public static Color Color(string key, Color fallback = default)
            => Application.Current?.TryFindResource(key) is Color c ? c : fallback;
    }
}

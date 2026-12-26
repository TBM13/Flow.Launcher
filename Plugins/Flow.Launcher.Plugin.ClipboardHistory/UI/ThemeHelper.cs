using System.Windows;
using System.Windows.Media;

namespace Flow.Launcher.Plugin.ClipboardHistory.UI;

internal static class ThemeHelper
{
    public static bool IsDarkTheme(FrameworkElement? element = null)
    {
        object? brush = element?.TryFindResource("TextFillColorPrimaryBrush")
            ?? Application.Current?.TryFindResource("TextFillColorPrimaryBrush");
        if (brush is SolidColorBrush solid)
            return (solid.Color.R + solid.Color.G + solid.Color.B) > 384;

        object? color05 = element?.TryFindResource("Color05B")
            ?? Application.Current?.TryFindResource("Color05B");
        if (color05 is SolidColorBrush solid05)
            return (solid05.Color.R + solid05.Color.G + solid05.Color.B) > 384;

        return true;
    }
}

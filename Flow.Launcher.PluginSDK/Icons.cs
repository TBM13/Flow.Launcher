using System.Windows;
using System.Windows.Media;

namespace Flow.Launcher.PluginSDK;

/// <summary>
/// Built-in frozen vector icons loaded once from <c>Resources/Icons.xaml</c>.
/// </summary>
public static class Icons
{
    private static readonly ResourceDictionary Dictionary = (ResourceDictionary)Application.LoadComponent(
        new Uri("/Flow.Launcher.PluginSDK;component/Resources/Icons.xaml", UriKind.Relative));

    public static ImageSource Themes { get; } = (ImageSource)Dictionary["ThemesIcon"];
    public static ImageSource Plugins { get; } = (ImageSource)Dictionary["PluginsIcon"];
    public static ImageSource Hotkeys { get; } = (ImageSource)Dictionary["HotkeysIcon"];
    public static ImageSource Info { get; } = (ImageSource)Dictionary["InfoIcon"];
    public static ImageSource LoadingPlaceholder { get; } = (ImageSource)Dictionary["LoadingIcon"];
    public static ImageSource Image { get; } = (ImageSource)Dictionary["ImageIcon"];
    public static ImageSource App { get; } = (ImageSource)Dictionary["AppIcon"];
    public static ImageSource AppError { get; } = (ImageSource)Dictionary["AppErrorIcon"];
}

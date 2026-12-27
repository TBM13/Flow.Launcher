using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.Logging;

namespace PowerLauncher.PluginSDK.Plugins;

/// <summary>
/// Carries metadata and host APIs passed to a plugin when it gets initialized.
/// </summary>
public record PluginInitContext
{
    public required PluginMetadata CurrentPluginMetadata { get; init; }
    public required Logger Logger { get; init; }
    public required ILauncherAPI Launcher { get; init; }
    public required INotificationAPI Notifications { get; init; }
    public required IClipboardAPI Clipboard { get; init; }
    public required IStorageAPI Storage { get; init; }
    public required IHotkeyAPI Hotkeys { get; init; }
    public required IInputCaptureAPI InputCapture { get; init; }
    public required IPluginAPI Plugins { get; init; }
    public required IImageLoader ImageLoader { get; init; }
    public required IStringMatcher StringMatcher { get; init; }
}

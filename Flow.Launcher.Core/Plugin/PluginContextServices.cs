using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Core.Plugin;

/// <summary>
/// Bundles the host APIs provided to plugins via <see cref="PluginInitContext"/>.
/// </summary>
public sealed record PluginContextServices(
    ILauncherAPI Launcher,
    INotificationAPI Notifications,
    IClipboardAPI Clipboard,
    IStorageAPI Storage,
    IHotkeyAPI Hotkeys,
    IInputCaptureAPI InputCapture,
    IPluginAPI Plugins,
    IImageLoader ImageLoader,
    IStringMatcher StringMatcher)
{
    public PluginInitContext CreateContext(PluginMetadata metadata, Logger logger) => new()
    {
        CurrentPluginMetadata = metadata,
        Logger = logger,
        Launcher = Launcher,
        Notifications = Notifications,
        Clipboard = Clipboard,
        Storage = Storage,
        Hotkeys = Hotkeys,
        InputCapture = InputCapture,
        Plugins = Plugins,
        ImageLoader = ImageLoader,
        StringMatcher = StringMatcher
    };
}

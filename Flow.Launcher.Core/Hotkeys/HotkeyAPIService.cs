using Flow.Launcher.Core.Plugin;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Core.Hotkeys;

/// <summary>
/// Implements <see cref="IHotkeyAPI"/> for dynamic runtime plugin hotkey registration.
/// </summary>
public sealed class HotkeyAPIService(
    PluginManager pluginManager,
    HotkeyManager hotkeyManager,
    INotificationAPI notifications) : IHotkeyAPI
{
    public void Register(string pluginId, HotkeyInfo hotkeyInfo)
    {
        PluginMetadata plugin = pluginManager.GetPluginForId(pluginId)
            ?? throw new KeyNotFoundException($"Plugin with ID '{pluginId}' was not found.");

        HotkeyConflict? conflict = hotkeyManager.RegisterHotkey(hotkeyInfo, plugin);
        if (conflict is not null)
        {
            notifications.Show(
                "Hotkey Conflict",
                $"{plugin.Name}: {conflict.HotkeyName} ({conflict.ConflictingHotkey.ToDisplayString()}) - {conflict.Reason}");
        }
    }

    public void Unregister(string hotkeyId, bool removeSavedBinding = false)
        => hotkeyManager.UnregisterHotkey(hotkeyId, removeSavedBinding);

    public Hotkey GetHotkey(string hotkeyId)
        => hotkeyManager.TryGetHotkeyInformation(hotkeyId, out HotkeyInfo? info)
            ? info.Hotkey
            : default;

    public bool TryResolveNavigation(Hotkey pressed, out NavigationAction action, out bool isFixed)
        => hotkeyManager.TryResolveNavigation(pressed, out action, out isFixed);
}

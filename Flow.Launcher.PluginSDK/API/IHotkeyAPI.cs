using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.PluginSDK.API;

/// <summary>
/// Dynamically registers and unregisters plugin hotkeys at runtime.
/// </summary>
public interface IHotkeyAPI
{
    /// <summary>
    /// Registers a hotkey for the specified plugin.
    /// </summary>
    /// <param name="pluginId">ID of the plugin registering the hotkey.</param>
    /// <param name="hotkeyInfo">The hotkey definition to register.</param>
    void Register(string pluginId, HotkeyInfo hotkeyInfo);

    /// <summary>
    /// Unregisters a previously registered hotkey.
    /// </summary>
    /// <param name="hotkeyId">ID of the hotkey to unregister.</param>
    /// <param name="removeSavedBinding">
    /// When <see langword="true"/>, also removes any saved user keybinding for this hotkey ID from settings.
    /// </param>
    void Unregister(string hotkeyId, bool removeSavedBinding = false);

    /// <summary>
    /// Returns the currently assigned <see cref="Hotkey"/> for a registered hotkey ID
    /// (including built-in IDs from <see cref="CoreHotkeyIds"/>), or <see langword="default"/> if disabled or not found.
    /// For built-in navigation hotkeys, this returns the user's optional extra hotkey.
    /// </summary>
    Hotkey GetHotkey(string hotkeyId);

    /// <summary>
    /// Resolves a pressed <see cref="Hotkey"/> into a built-in <see cref="NavigationAction"/>,
    /// matching either the fixed primary key or a user-configured extra hotkey.
    /// </summary>
    bool TryResolveNavigation(Hotkey pressed, out NavigationAction action, out bool isFixed);
}

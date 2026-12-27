using PowerLauncher.PluginSDK;
using PowerLauncher.PluginSDK.Hotkeys;
using PowerLauncher.PluginSDK.Plugins;

namespace PowerLauncher.Plugin.Program.Programs;

public interface IProgram
{
    string Name { get; }
    string UniqueIdentifier { get; }
    string Location { get; }
    Result? CreateResult(ReadOnlySpan<char> query, Settings.Settings settings, PluginInitContext context);
    IEnumerable<ContextMenuItem> CreateContextMenus(
        PluginInitContext context,
        HotkeyInfo? openContainingFolderHotkey = null,
        HotkeyInfo? runAsAdminHotkey = null);
}

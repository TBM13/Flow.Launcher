namespace Flow.Launcher.PluginSDK.Plugins.Interfaces;

/// <summary>
/// Adds support for presenting additional options for a given <see cref="Result"/> in a context menu.
/// </summary>
public interface IContextMenu
{
    /// <summary>
    /// Gets the context menu items for the given result.
    /// </summary>
    IEnumerable<ContextMenuItem> LoadContextMenus(Result selectedResult, ActionContext context);
}

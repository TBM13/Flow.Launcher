namespace Flow.Launcher.PluginSDK.API;

/// <summary>
/// Controls Flow Launcher's main window, active query, settings dialog, and application lifecycle.
/// </summary>
public interface ILauncherAPI
{
    /// <summary>
    /// Gets whether the main launcher window is currently visible.
    /// </summary>
    bool IsMainWindowVisible { get; }

    /// <summary>
    /// Returns whether the specified plugin is participating in Flow Launcher's current query.
    /// </summary>
    bool IsPluginActiveInCurrentQuery(string pluginId);

    /// <summary>
    /// Shows the main launcher window.
    /// </summary>
    void ShowMainWindow();

    /// <summary>
    /// Hides the main launcher window.
    /// </summary>
    void HideMainWindow();

    /// <summary>
    /// Changes Flow Launcher's query text.
    /// When viewing a context menu, returns to search results before applying the new query.
    /// </summary>
    /// <param name="query">New query text.</param>
    /// <param name="requery">
    /// Forces a re-query even when <paramref name="query"/> matches the current query text.
    /// </param>
    void ChangeQuery(string query, bool requery = false);

    /// <summary>
    /// Re-runs the current query.
    /// When viewing a context menu, returns to search results before re-querying.
    /// </summary>
    /// <param name="reselect">
    /// Selects the first result after reloading when <see langword="true"/>; preserves the previous selection when <see langword="false"/>.
    /// </param>
    void ReQuery(bool reselect = true);

    /// <summary>
    /// Opens or activates Flow Launcher's settings window.
    /// </summary>
    void OpenSettings();

    /// <summary>
    /// Saves all Flow Launcher and plugin settings, caches, and state.
    /// </summary>
    void SaveAllSettings();

    /// <summary>
    /// Restarts Flow Launcher without changing process privileges.
    /// </summary>
    void RestartApp();
}

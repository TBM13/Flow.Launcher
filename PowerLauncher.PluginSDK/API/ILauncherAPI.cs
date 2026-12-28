namespace PowerLauncher.PluginSDK.API;

/// <summary>
/// Controls PowerLauncher's launcher window, active query, settings dialog, and application lifecycle.
/// </summary>
public interface ILauncherAPI
{
    /// <summary>
    /// Gets whether the launcher window is currently visible.
    /// </summary>
    bool IsLauncherWindowVisible { get; }

    /// <summary>
    /// Returns whether the specified plugin is participating in PowerLauncher's current query.
    /// </summary>
    bool IsPluginActiveInCurrentQuery(string pluginId);

    /// <summary>
    /// Shows the launcher window.
    /// </summary>
    void ShowLauncherWindow();

    /// <summary>
    /// Hides the launcher window.
    /// </summary>
    void HideLauncherWindow();

    /// <summary>
    /// Changes PowerLauncher's query text.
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
    /// Opens or activates PowerLauncher's settings window.
    /// </summary>
    void OpenSettings();

    /// <summary>
    /// Saves all PowerLauncher and plugin settings, caches, and state.
    /// </summary>
    void SaveAllSettings();

    /// <summary>
    /// Restarts PowerLauncher without changing process privileges.
    /// </summary>
    void RestartApp();
}

using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.PluginSDK.API;

/// <summary>
/// Queries metadata about plugins loaded in Flow Launcher.
/// </summary>
public interface IPluginAPI
{
    /// <summary>
    /// Gets all initialized plugins.
    /// </summary>
    /// <param name="includeFailed">Whether to also include plugins that failed to initialize.</param>
    IReadOnlyList<PluginMetadata> GetAllInitializedPlugins(bool includeFailed = false);
}

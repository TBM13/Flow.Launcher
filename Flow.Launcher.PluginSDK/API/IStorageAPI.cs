namespace Flow.Launcher.PluginSDK.API;

/// <summary>
/// Loads and saves plugin settings (JSON) and binary caches (MemoryPack).
/// </summary>
public interface IStorageAPI
{
    /// <summary>
    /// Loads the plugin's JSON settings of type <typeparamref name="T"/>, creating a new instance if none exists on disk.
    /// Loaded instances are tracked and automatically saved on application exit.
    /// </summary>
    T LoadSettings<T>() where T : class, new();

    /// <summary>
    /// Saves the previously loaded plugin settings instance of type <typeparamref name="T"/>.
    /// </summary>
    void SaveSettings<T>() where T : class, new();

    /// <summary>
    /// Loads a MemoryPack binary cache of type <typeparamref name="T"/>, creating a new instance if none exists on disk.
    /// Loaded caches are tracked and automatically saved on application exit.
    /// </summary>
    /// <param name="cacheName">Cache file name (without extension).</param>
    /// <param name="cacheDirectory">Cache directory path (typically <c>CurrentPluginMetadata.PluginCacheDirectoryPath</c>).</param>
    Task<T> LoadCacheAsync<T>(string cacheName, string cacheDirectory) where T : class, new();

    /// <summary>
    /// Saves a previously loaded MemoryPack binary cache of type <typeparamref name="T"/>.
    /// </summary>
    /// <param name="cacheName">Cache file name (without extension).</param>
    /// <param name="cacheDirectory">Cache directory path (typically <c>CurrentPluginMetadata.PluginCacheDirectoryPath</c>).</param>
    void SaveCache<T>(string cacheName, string cacheDirectory) where T : class, new();
}

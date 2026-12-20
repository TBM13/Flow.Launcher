using System.Collections.Concurrent;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.PluginSDK.API;
using Microsoft.Extensions.Logging;

namespace Flow.Launcher.Core.Storage;

/// <summary>
/// Manages per-plugin JSON settings storage and MemoryPack binary cache storage.
/// </summary>
public sealed class PluginStorageService : IStorageAPI
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly PluginSDK.Logging.Logger<PluginStorageService> _logger;
    private readonly string _settingsRootDirectory;
    private readonly string _cacheRootDirectory;
    private readonly ConcurrentDictionary<Type, ISavable> _pluginJsonStorages = new();
    private readonly ConcurrentDictionary<(string CacheName, string CacheDirectory, Type Type), ISavable> _pluginBinaryStorages = new();

    public PluginStorageService(ILoggerFactory loggerFactory)
        : this(loggerFactory, DataLocation.PluginSettingsDirectory, DataLocation.PluginCacheDirectory)
    {
    }

    internal PluginStorageService(
        ILoggerFactory loggerFactory,
        string settingsRootDirectory,
        string cacheRootDirectory)
    {
        _loggerFactory = loggerFactory;
        _logger = new(loggerFactory);
        _settingsRootDirectory = settingsRootDirectory;
        _cacheRootDirectory = cacheRootDirectory;
    }

    public T LoadSettings<T>() where T : class, new()
    {
        ISavable storage = _pluginJsonStorages.GetOrAdd(
            typeof(T),
            static (t, self) =>
            {
                string assemblyName = t.Assembly.GetName().Name
                    ?? throw new InvalidOperationException("Plugin's assembly name was null");

                return new JsonStorage<T>(
                    self._loggerFactory,
                    Path.Combine(self._settingsRootDirectory, assemblyName, $"{t.Name}.json"));
            },
            this);

        return ((JsonStorage<T>)storage).TryLoad();
    }

    public void SaveSettings<T>() where T : class, new()
    {
        Type type = typeof(T);
        if (_pluginJsonStorages.TryGetValue(type, out ISavable? value))
        {
            value.TrySaveIfLoaded();
        }
        else
        {
            _logger.LogWarn($"SaveSettings<{type.Name}> called before LoadSettings; skipping save.");
        }
    }

    public Task<T> LoadCacheAsync<T>(string cacheName, string cacheDirectory) where T : class, new()
    {
        ISavable storage = _pluginBinaryStorages.GetOrAdd(
            (cacheName, cacheDirectory, typeof(T)),
            static (key, self) => new BinaryStorage<T>(
                self._loggerFactory,
                Path.Combine(self._cacheRootDirectory, key.CacheDirectory, $"{key.CacheName}.cache")),
            this);

        return ((BinaryStorage<T>)storage).TryLoadAsync().AsTask();
    }

    public void SaveCache<T>(string cacheName, string cacheDirectory) where T : class, new()
    {
        if (_pluginBinaryStorages.TryGetValue((cacheName, cacheDirectory, typeof(T)), out ISavable? value))
        {
            value.TrySaveIfLoaded();
        }
        else
        {
            _logger.LogWarn($"SaveCache<{typeof(T).Name}>('{cacheName}') called before LoadCacheAsync; skipping save.");
        }
    }

    public void SaveAllSettings()
    {
        foreach (ISavable savable in _pluginJsonStorages.Values)
            savable.TrySaveIfLoaded();
    }

    public void SaveAllCaches()
    {
        foreach (ISavable savable in _pluginBinaryStorages.Values)
            savable.TrySaveIfLoaded();
    }
}

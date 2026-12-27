using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using PowerLauncher.Core.Hotkeys;
using PowerLauncher.Core.UserSettings;
using PowerLauncher.PluginSDK;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.Hotkeys;
using PowerLauncher.PluginSDK.Plugins;
using PowerLauncher.PluginSDK.Plugins.Interfaces;
using Microsoft.Extensions.Logging;

namespace PowerLauncher.Core.Plugin;

public class PluginManager : IPluginAPI, IAsyncDisposable
{
    private static readonly PluginMetadata[] DefaultPlugins =
    [
        PowerLauncher.Plugin.Calculator.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.ClipboardHistory.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.ColorPicker.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.MagicQuery.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.Program.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.WindowsSettings.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.Explorer.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.WindowsRegistry.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.Sys.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.ProcessKiller.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.WindowsServices.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.WindowsTasks.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.WindowsDevices.PluginMetadataDefinition.Metadata,
        PowerLauncher.Plugin.PluginIndicator.PluginMetadataDefinition.Metadata,
    ];

    private enum PluginInitState : byte
    {
        Uninitialized,
        Initializing,
        Initialized,
        Failed
    }

    private sealed class PluginEntry(PluginMetadata metadata)
    {
        public PluginMetadata Metadata { get; } = metadata;
        public SemaphoreSlim LifecycleLock { get; } = new(1, 1);
        public volatile PluginInitState State = PluginInitState.Uninitialized;
    }

    private readonly ILoggerFactory _loggerFactory;
    private readonly PluginSDK.Logging.Logger<PluginManager> _logger;
    private readonly HotkeyManager? _hotkeyManager;
    private readonly PluginMetadata[] _plugins;
    private readonly PluginEntry[] _entries;
    private readonly FrozenDictionary<string, PluginEntry> _pluginsById;
    private readonly Lock _keywordsLock = new();
    private readonly Lock _priorityLock = new();

    private PluginsSettings? _settings;
    private PluginContextServices? _services;
    private ILauncherAPI? _launcher;
    private volatile PluginEntry[] _magicQueryEntries = [];
    private volatile FrozenDictionary<string, int> _pluginRanks = FrozenDictionary<string, int>.Empty;
    private volatile FrozenDictionary<string, PluginMetadata> _nonGlobalPlugins = FrozenDictionary<string, PluginMetadata>.Empty;
    private volatile PluginMetadata[] _globalPlugins = [];
    private volatile PluginMetadata[] _initializedPlugins = [];
    private bool _disposed;

    public PluginManager(ILoggerFactory loggerFactory, HotkeyManager hotkeyManager)
        : this(loggerFactory, DefaultPlugins, hotkeyManager)
    {
    }

    internal PluginManager(ILoggerFactory loggerFactory, IEnumerable<PluginMetadata> plugins, HotkeyManager? hotkeyManager = null)
    {
        _loggerFactory = loggerFactory;
        _logger = new(loggerFactory);
        _hotkeyManager = hotkeyManager;
        _plugins = [.. plugins];
        _entries = new PluginEntry[_plugins.Length];

        Dictionary<string, PluginEntry> entries = new(_plugins.Length, StringComparer.Ordinal);
        for (int i = 0; i < _plugins.Length; i++)
        {
            PluginMetadata plugin = _plugins[i];
            PluginEntry entry = new(plugin);
            if (!entries.TryAdd(plugin.ID, entry))
                throw new InvalidOperationException($"Plugin with ID {plugin.ID} is already loaded");

            _entries[i] = entry;
        }

        _pluginsById = entries.ToFrozenDictionary(StringComparer.Ordinal);
        RebuildPriorityCaches();
        RebuildActionKeywordCaches();
    }

    /// <summary>
    /// Applies persisted settings and configures per-plugin directories.
    /// </summary>
    public void LoadPlugins(PluginsSettings settings)
    {
        _settings = settings;
        _initializedPlugins = [];
        settings.UpdatePluginSettings(_plugins);
        lock (_priorityLock)
            RebuildPriorityCaches();

        foreach (PluginEntry entry in _entries)
        {
            PluginMetadata plugin = entry.Metadata;
            plugin.PluginSettingsDirectoryPath = Path.Combine(DataLocation.PluginSettingsDirectory, plugin.ID);
            plugin.PluginCacheDirectoryPath = Path.Combine(DataLocation.PluginCacheDirectory, plugin.ID);
            entry.State = PluginInitState.Uninitialized;
        }

        RebuildActionKeywordCaches();
    }

    /// <summary>
    /// Enables or disables a plugin at runtime, initializing it on enable (and registering its hotkeys)
    /// or unregistering its hotkeys and disposing it via <see cref="IPlugin.DisposeAsync"/> on disable.
    /// </summary>
    /// <returns><see langword="true"/> if the plugin reached the requested state; <see langword="false"/> if re-initialization failed.</returns>
    public async Task<bool> SetPluginDisabledAsync(string id, bool disabled)
    {
        if (!_pluginsById.TryGetValue(id, out PluginEntry? entry))
            throw new KeyNotFoundException($"Plugin with ID '{id}' was not found.");

        await entry.LifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            PluginMetadata metadata = entry.Metadata;
            if (metadata.Disabled == disabled
                && (disabled ? entry.State == PluginInitState.Uninitialized : entry.State == PluginInitState.Initialized))
            {
                return true;
            }

            if (disabled)
            {
                metadata.Disabled = true;
                if (_settings?.GetPluginSettings(id) is { } pluginSettings)
                    pluginSettings.Disabled = true;

                _hotkeyManager?.UnregisterPluginHotkeys(id);

                if (entry.State != PluginInitState.Uninitialized)
                {
                    entry.State = PluginInitState.Uninitialized;
                    RebuildInitializedPluginsCache();
                    await DisposeSinglePluginWithTimeoutAsync(metadata).ConfigureAwait(false);
                }

                return true;
            }
            else
            {
                metadata.Disabled = false;
                if (_settings?.GetPluginSettings(id) is { } pluginSettings)
                    pluginSettings.Disabled = false;

                bool succeeded = await InitSinglePluginAsync(entry, _services).ConfigureAwait(false);
                RebuildInitializedPluginsCache();

                if (!succeeded)
                {
                    _services?.Notifications?.Show(
                        "Fail to Init Plugins",
                        $"Plugins: {metadata.Name} - fail to load and would be disabled, please contact plugin creator for help");
                    return false;
                }

                RegisterPluginHotkeysAndNotify(entry, _services?.Notifications);
                return true;
            }
        }
        finally
        {
            entry.LifecycleLock.Release();
        }
    }

    /// <summary>
    /// Updates a plugin's priority (higher value = higher priority) and rebuilds ranking caches.
    /// </summary>
    public void SetPluginPriority(string id, int priority)
    {
        if (!_pluginsById.TryGetValue(id, out PluginEntry? entry))
            throw new KeyNotFoundException($"Plugin with ID '{id}' was not found.");

        lock (_priorityLock)
        {
            entry.Metadata.Priority = priority;

            if (_settings?.GetPluginSettings(id) is { } pluginSettings)
                pluginSettings.Priority = priority;

            RebuildPriorityCaches();
        }
    }

    private void RebuildPriorityCaches()
    {
        // LINQ OrderByDescending is stable, so plugins with the same priority keep registration order.
        PluginMetadata[] sorted = [.. _plugins.OrderByDescending(static p => p.Priority)];

        Dictionary<string, int> ranks = new(_plugins.Length, StringComparer.Ordinal);
        int currentRank = -1;
        int previousPriority = 0;

        for (int i = 0; i < sorted.Length; i++)
        {
            PluginMetadata plugin = sorted[i];
            if (i == 0 || plugin.Priority != previousPriority)
            {
                currentRank++;
                previousPriority = plugin.Priority;
            }

            ranks[plugin.ID] = currentRank;
        }

        PluginEntry[] magicEntries =
        [
            .. sorted
                .Where(static p => p.Plugin is IMagicQueryProvider)
                .Select(p => _pluginsById[p.ID])
        ];

        _pluginRanks = ranks.ToFrozenDictionary(StringComparer.Ordinal);
        _magicQueryEntries = magicEntries;
    }

    public FrozenDictionary<string, int> GetPluginRanks() => _pluginRanks;

    /// <summary>
    /// Initializes all enabled plugins asynchronously in parallel. Disabled plugins remain uninitialized until enabled.
    /// </summary>
    public async Task InitializePluginsAsync(PluginContextServices? services = null)
    {
        _services = services;
        _launcher = services?.Launcher;
        INotificationAPI? notifications = services?.Notifications;

        Task[] initTasks =
        [
            .. _entries
                .Where(static entry => !entry.Metadata.Disabled)
                .Select(entry => Task.Run(async () =>
                {
                    await entry.LifecycleLock.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        if (!entry.Metadata.Disabled)
                            await InitSinglePluginAsync(entry, services).ConfigureAwait(false);
                    }
                    finally
                    {
                        entry.LifecycleLock.Release();
                    }
                }))
        ];

        await Task.WhenAll(initTasks).ConfigureAwait(false);

        RebuildInitializedPluginsCache();

        RegisterInitializedPluginHotkeys(notifications);

        List<string> failed = [.. _entries
            .Where(p => p.State == PluginInitState.Failed)
            .Select(p => p.Metadata.Name)];

        if (failed.Count > 0)
        {
            notifications?.Show(
                "Fail to Init Plugins",
                $"Plugins: {string.Join(",", failed)} - fail to load and would be disabled, please contact plugin creator for help");
        }
    }

    private async Task<bool> InitSinglePluginAsync(PluginEntry entry, PluginContextServices? services)
    {
        PluginMetadata metadata = entry.Metadata;
        entry.State = PluginInitState.Initializing;
        ILogger rawLogger = _loggerFactory.CreateLogger(metadata.Name);

        try
        {
            PluginInitContext context = services is not null
                ? services.CreateContext(metadata, new(rawLogger))
                : new PluginInitContext
                {
                    CurrentPluginMetadata = metadata,
                    Logger = new(rawLogger),
                    Launcher = null!,
                    Notifications = null!,
                    Clipboard = null!,
                    Storage = null!,
                    Hotkeys = null!,
                    InputCapture = null!,
                    Plugins = this,
                    ImageLoader = null!,
                    StringMatcher = null!
                };

            await metadata.Plugin.InitAsync(context).ConfigureAwait(false);
            entry.State = PluginInitState.Initialized;
            return true;
        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Fail to Init plugin: {metadata.Name}");
            metadata.Disabled = true;

            if (_settings?.GetPluginSettings(metadata.ID) is { } pluginSettings)
                pluginSettings.Disabled = true;

            _logger.LogDebug($"Disable plugin <{metadata.Name}> because init failed");
            entry.State = PluginInitState.Failed;
            return false;
        }
    }

    private void RebuildInitializedPluginsCache()
    {
        _initializedPlugins = [.. _entries
            .Where(static e => e.State == PluginInitState.Initialized)
            .Select(static e => e.Metadata)];
    }

    private void RegisterPluginHotkeysAndNotify(PluginEntry entry, INotificationAPI? notifications)
    {
        if (_hotkeyManager is null || entry.State != PluginInitState.Initialized)
            return;

        if (entry.Metadata.Plugin is not IHotkeysProvider provider)
            return;

        try
        {
            IEnumerable<HotkeyInfo> hotkeys = provider.RegisterHotkeys();
            IReadOnlyList<HotkeyConflict> conflicts = _hotkeyManager.RegisterPluginHotkeys(entry.Metadata, hotkeys);
            if (conflicts.Count > 0)
            {
                string summary = string.Join(
                    "\n",
                    conflicts.Select(static c =>
                        $"{(c.PluginName is not null ? $"{c.PluginName}: " : string.Empty)}{c.HotkeyName} ({c.ConflictingHotkey.ToDisplayString()}) - {c.Reason}"));

                notifications?.Show(
                    "Hotkey Conflict",
                    $"Some plugin hotkeys were disabled due to conflicts:\n{summary}");
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Failed to register hotkeys for plugin <{entry.Metadata.Name}>");
        }
    }

    private void RegisterInitializedPluginHotkeys(INotificationAPI? notifications)
    {
        if (_hotkeyManager is null)
            return;

        List<HotkeyConflict> allConflicts = [];

        // Register in deterministic plugin order after concurrent initialization completes
        foreach (PluginEntry entry in _entries)
        {
            if (entry.State != PluginInitState.Initialized)
                continue;

            if (entry.Metadata.Plugin is not IHotkeysProvider provider)
                continue;

            try
            {
                IEnumerable<HotkeyInfo> hotkeys = provider.RegisterHotkeys();
                IReadOnlyList<HotkeyConflict> conflicts = _hotkeyManager.RegisterPluginHotkeys(entry.Metadata, hotkeys);
                allConflicts.AddRange(conflicts);
            }
            catch (Exception e)
            {
                _logger.LogError(e, $"Failed to register hotkeys for plugin <{entry.Metadata.Name}>");
            }
        }

        if (allConflicts.Count > 0)
        {
            string summary = string.Join(
                "\n",
                allConflicts.Select(static c =>
                    $"{(c.PluginName is not null ? $"{c.PluginName}: " : string.Empty)}{c.HotkeyName} ({c.ConflictingHotkey.ToDisplayString()}) - {c.Reason}"));

            notifications?.Show(
                "Hotkey Conflict",
                $"Some plugin hotkeys were disabled due to conflicts:\n{summary}");
        }
    }

    private void RebuildActionKeywordCaches()
    {
        lock (_keywordsLock)
        {
            Dictionary<string, PluginMetadata> nonGlobal = new(StringComparer.Ordinal);
            List<PluginMetadata> global = [];

            foreach (PluginMetadata plugin in _plugins)
            {
                if (plugin.GlobalQueryEnabled)
                    global.Add(plugin);

                foreach (string actionKeyword in plugin.ActionKeywords.Distinct(StringComparer.Ordinal))
                    nonGlobal.TryAdd(actionKeyword, plugin);
            }

            _nonGlobalPlugins = nonGlobal.ToFrozenDictionary(StringComparer.Ordinal);
            _globalPlugins = [.. global];
        }
    }

    public Query BuildQuery(string rawQuery, bool isReQuery)
        => QueryBuilder.Build(rawQuery, isReQuery, _nonGlobalPlugins);

    public IReadOnlyList<PluginMetadata> ValidPluginsForQuery(Query query)
    {
        if (!string.IsNullOrEmpty(query.ActionKeyword)
            && _nonGlobalPlugins.TryGetValue(query.ActionKeyword, out PluginMetadata? plugin))
        {
            return [plugin];
        }

        return _globalPlugins;
    }

    public async IAsyncEnumerable<Result> QueryForPluginAsync(
        PluginMetadata metadata,
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        if (!_pluginsById.TryGetValue(metadata.ID, out PluginEntry? entry)
            || entry.State == PluginInitState.Failed)
        {
            yield break;
        }

        if (entry.State != PluginInitState.Initialized)
        {
            yield return new Result
            {
                Title = $"{metadata.Name}: This plugin is still initializing...",
                Icon = metadata.Icon?.Value,
                IconOrGlyph = metadata.Icon is null ? metadata.IcoPath : null,
                Action = _ =>
                {
                    _launcher?.ReQuery();
                    return false;
                }
            };
            yield break;
        }

        IAsyncEnumerator<Result>? enumerator = null;
        Exception? queryException = null;
        try
        {
            enumerator = metadata.Plugin.QueryAsync(query, token).GetAsyncEnumerator(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            yield break;
        }
        catch (Exception e)
        {
            queryException = e;
        }

        if (queryException is not null)
        {
            yield return HandleQueryException(metadata, queryException);
            yield break;
        }

        if (enumerator is null)
            yield break;

        try
        {
            while (true)
            {
                Result current = null!;
                bool moved = false;
                try
                {
                    moved = await enumerator.MoveNextAsync().ConfigureAwait(false);
                    if (moved)
                        current = enumerator.Current;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    yield break;
                }
                catch (Exception e)
                {
                    queryException = e;
                }

                if (queryException is not null)
                {
                    yield return HandleQueryException(metadata, queryException);
                    yield break;
                }

                if (!moved || token.IsCancellationRequested)
                    yield break;

                yield return current;
            }
        }
        finally
        {
            try
            {
                await enumerator.DisposeAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                _logger.LogError(e, $"Failed to dispose query enumerator for plugin: {metadata.Name}");
            }
        }
    }

    private Result HandleQueryException(PluginMetadata metadata, Exception e)
    {
        _logger.LogError(e, $"Failed to query plugin: {metadata.Name}");
        return new Result
        {
            Title = $"{metadata.Name}: Failed to respond!",
            IconOrGlyph = Constant.ErrorIcon,
            Action = _ => throw new PluginException(metadata, e)
        };
    }

    public PluginMetadata? GetPluginById(string id)
        => _pluginsById.TryGetValue(id, out PluginEntry? entry) ? entry.Metadata : null;

    public string? GenerateMagicQuery()
    {
        PluginEntry[] entries = _magicQueryEntries;
        if (entries.Length == 0)
            return null;

        foreach (PluginEntry entry in entries)
        {
            if (entry.State != PluginInitState.Initialized || entry.Metadata.Disabled)
                continue;

            PluginMetadata metadata = entry.Metadata;
            if (metadata.Plugin is IMagicQueryProvider provider)
            {
                try
                {
                    string? query = provider.GenerateMagicQuery();
                    if (query is not null)
                        return query;
                }
                catch (Exception e)
                {
                    _logger.LogError(e, $"Failed to generate magic query for plugin <{metadata.Name}>");
                }
            }
        }

        return null;
    }

    public IReadOnlyList<PluginMetadata> GetAllLoadedPlugins() => _plugins;

    public IReadOnlyList<PluginMetadata> GetAllInitializedPlugins(bool includeFailed = false)
    {
        if (!includeFailed)
            return _initializedPlugins;

        return [.. _entries
            .Where(p => p.State is PluginInitState.Initialized or PluginInitState.Failed)
            .Select(p => p.Metadata)];
    }

    /// <summary>
    /// Gets the specified plugin, or null if not found.
    /// </summary>
    /// <remarks>
    /// Plugin may not be initialized, so do not use its plugin model to execute any commands.
    /// </remarks>
    public PluginMetadata? GetPluginForId(string id)
        => _pluginsById.TryGetValue(id, out PluginEntry? entry) ? entry.Metadata : null;

    public async Task<ContextMenuSession> GetContextMenusForPluginAsync(
        string pluginId,
        Result result,
        ActionContext context,
        CancellationToken token = default)
    {
        if (!_pluginsById.TryGetValue(pluginId, out PluginEntry? entry)
            || entry.State != PluginInitState.Initialized
            || entry.Metadata.Plugin is not IContextMenu contextMenu)
        {
            return ContextMenuSession.Empty;
        }

        try
        {
            return await Task.Run(() =>
            {
                IEnumerable<ContextMenuItem> raw = contextMenu.LoadContextMenus(result, context);
                IDisposable? owner = raw as IDisposable;
                try
                {
                    List<ContextMenuItem> items = [];
                    foreach (ContextMenuItem menu in raw)
                    {
                        token.ThrowIfCancellationRequested();
                        if (menu.IsExtendedOnly && !context.ShowExtendedContextMenu)
                            continue;
                        items.Add(menu);
                    }
                    return new ContextMenuSession(items, owner);
                }
                catch
                {
                    owner?.Dispose();
                    throw;
                }
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ContextMenuSession.Empty;
        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Can't load context menus for plugin <{entry.Metadata.Name}>");
            return ContextMenuSession.Empty;
        }
    }

    public PluginMetadata? GetPluginForActionKeyword(string actionKeyword)
        => _nonGlobalPlugins.GetValueOrDefault(actionKeyword);

    public bool ActionKeywordRegistered(string actionKeyword)
        => GetPluginForActionKeyword(actionKeyword) is not null;

    /// <summary>
    /// Sets whether a plugin is enabled on global queries.
    /// </summary>
    public void SetGlobalQueryEnabled(string id, bool enabled)
    {
        if (!_pluginsById.TryGetValue(id, out PluginEntry? entry))
            throw new KeyNotFoundException($"Plugin with ID '{id}' was not found.");

        lock (_keywordsLock)
        {
            PluginMetadata plugin = entry.Metadata;
            plugin.GlobalQueryEnabled = enabled;

            if (_settings?.GetPluginSettings(id) is { } pluginSettings)
                pluginSettings.GlobalQueryEnabled = enabled;

            RebuildActionKeywordCaches();
        }
    }

    /// <summary>
    /// Adds an action keyword to a plugin.
    /// </summary>
    public void AddActionKeyword(string id, string newActionKeyword)
    {
        if (!_pluginsById.TryGetValue(id, out PluginEntry? entry))
            throw new KeyNotFoundException($"Plugin with ID '{id}' was not found.");

        lock (_keywordsLock)
        {
            PluginMetadata plugin = entry.Metadata;
            if (!plugin.ActionKeywords.Contains(newActionKeyword, StringComparer.Ordinal))
                plugin.ActionKeywords.Add(newActionKeyword);

            if (_settings?.GetPluginSettings(id) is { } pluginSettings
                && !pluginSettings.ActionKeywords.Contains(newActionKeyword, StringComparer.Ordinal))
            {
                pluginSettings.ActionKeywords.Add(newActionKeyword);
            }

            RebuildActionKeywordCaches();
        }
    }

    /// <summary>
    /// Removes an action keyword from a plugin.
    /// </summary>
    public void RemoveActionKeyword(string id, string oldActionKeyword)
    {
        if (!_pluginsById.TryGetValue(id, out PluginEntry? entry))
            throw new KeyNotFoundException($"Plugin with ID '{id}' was not found.");

        lock (_keywordsLock)
        {
            PluginMetadata plugin = entry.Metadata;
            plugin.ActionKeywords.Remove(oldActionKeyword);

            _settings?.GetPluginSettings(id)?.ActionKeywords.Remove(oldActionKeyword);

            RebuildActionKeywordCaches();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, true))
            return;

        (string Name, Task Task)[] disposeEntries = [.. _entries
            .Where(e => e.State != PluginInitState.Uninitialized)
            .Select(e => (e.Metadata.Name, DisposePluginAsync(e.Metadata.Plugin)))];

        if (disposeEntries.Length == 0)
            return;

        _logger.LogInfo($"Disposing {disposeEntries.Length} plugins");
        Task allDisposedTask = Task.WhenAll(disposeEntries.Select(static e => e.Task));
        try
        {
            await allDisposedTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            string timedOutPlugins = string.Join(", ", disposeEntries
                .Where(static e => !e.Task.IsCompleted)
                .Select(static e => e.Name));
            _logger.LogWarn($"One or more plugins timed out during disposal: {timedOutPlugins}");
            _ = allDisposedTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            foreach ((_, Task disposeTask) in disposeEntries)
            {
                if (!disposeTask.IsCompleted)
                    _ = disposeTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
        }
        catch
        {
            // Faulted plugin exceptions are aggregated and logged below.
        }

        List<Exception> exceptions = [.. disposeEntries
            .Where(static e => e.Task.IsFaulted && e.Task.Exception is not null)
            .SelectMany(static e => e.Task.Exception!.InnerExceptions)];

        if (exceptions.Count > 0)
        {
            _logger.LogError(
                new AggregateException(exceptions),
                $"{exceptions.Count} plugin(s) failed to dispose");
        }

        foreach (PluginEntry entry in _entries)
            entry.LifecycleLock.Dispose();
    }

    private async Task DisposeSinglePluginWithTimeoutAsync(PluginMetadata metadata)
    {
        Task disposeTask = DisposePluginAsync(metadata.Plugin);
        try
        {
            await disposeTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger.LogWarn($"Plugin timed out during disposal: {metadata.Name}");
            _ = disposeTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Plugin <{metadata.Name}> failed to dispose");
        }
    }

    private static async Task DisposePluginAsync(IPlugin plugin)
        => await plugin.DisposeAsync().ConfigureAwait(false);
}

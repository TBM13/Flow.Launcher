using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Core.Hotkeys;

public sealed record HotkeyConflict(
    string HotkeyId,
    string HotkeyName,
    string? PluginName,
    Hotkey ConflictingHotkey,
    string Reason);

/// <summary>
/// Manages, validates, persists, and dispatches all registered hotkeys in Flow Launcher.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private sealed class RegisteredHotkey(string? pluginId, string? pluginName, HotkeyInfo info, bool isPluginEnabled)
    {
        public string? PluginId { get; } = pluginId;
        public string? PluginName { get; } = pluginName;
        public HotkeyInfo Info { get; } = info;
        public bool IsPluginEnabled { get; set; } = isPluginEnabled;
        public Hotkey ActiveHotkey { get; set; }
    }

    private readonly Logger<HotkeyManager> _logger;
    private readonly ISettingsAPI _settings;
    private readonly IGlobalHotkeyService _globalHotkeyService;
    private readonly Lock _lock = new();

    private readonly Dictionary<string, RegisteredHotkey> _allHotkeys = new(StringComparer.Ordinal);
    private readonly List<RegisteredHotkey> _orderedHotkeys = [];

    // Active (currently dispatchable) hotkeys
    private readonly Dictionary<Hotkey, RegisteredHotkey> _enabledGlobalHotkeys = [];
    private readonly Dictionary<Hotkey, RegisteredHotkey> _fixedAppHotkeys = [];
    private readonly Dictionary<Hotkey, RegisteredHotkey> _enabledAppHotkeys = [];
    private readonly Dictionary<string, Dictionary<Hotkey, RegisteredHotkey>> _enabledResultHotkeys = new(StringComparer.Ordinal);

    private bool _disposed;

    /// <summary>
    /// Raised when a global hotkey combination is captured while global hotkey recording mode is active.
    /// </summary>
    public event Action<Hotkey>? OnGlobalHotkeyRecorded;

    /// <summary>
    /// Raised when hotkeys are registered, unregistered, or plugin hotkey activation changes.
    /// </summary>
    public event Action? HotkeysChanged;

    public HotkeyManager(
        Logger<HotkeyManager> logger,
        ISettingsAPI settings,
        IGlobalHotkeyService globalHotkeyService)
    {
        _logger = logger;
        _settings = settings;
        _globalHotkeyService = globalHotkeyService;

        _globalHotkeyService.Initialize();
        _globalHotkeyService.SetIgnoreHotkeysOnFullscreen(_settings.IgnoreHotkeysOnFullscreen);
        _settings.PropertyChanged += OnSettingsPropertyChanged;

        foreach (GlobalHotkeyInfo hotkey in DefaultHotkeys.CreateGlobalHotkeys())
            RegisterHotkeyInternal(hotkey, plugin: null, syncGlobalService: false);

        foreach (AppHotkeyInfo hotkey in DefaultHotkeys.CreateAppHotkeys())
            RegisterHotkeyInternal(hotkey, plugin: null, syncGlobalService: false);

        SyncGlobalHotkeys();

        _globalHotkeyService.OnHotkeyTriggered += OnGlobalHotkeyTriggered;
        _globalHotkeyService.OnHotkeyRecorded += HandleGlobalHotkeyRecorded;
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ISettingsAPI.IgnoreHotkeysOnFullscreen))
            _globalHotkeyService.SetIgnoreHotkeysOnFullscreen(_settings.IgnoreHotkeysOnFullscreen);
    }

    private void HandleGlobalHotkeyRecorded(Hotkey hotkey)
    {
        try
        {
            OnGlobalHotkeyRecorded?.Invoke(hotkey);
        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Failed to handle recorded global hotkey '{hotkey}'");
        }
    }

    private void OnGlobalHotkeyTriggered(Hotkey hotkey)
    {
        GlobalHotkeyInfo? hotkeyInfo;
        lock (_lock)
        {
            if (!_enabledGlobalHotkeys.TryGetValue(hotkey, out RegisteredHotkey? entry)
                || entry.Info is not GlobalHotkeyInfo globalInfo)
            {
                return;
            }

            hotkeyInfo = globalInfo;
        }

        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null)
        {
            dispatcher.BeginInvoke(DispatcherPriority.Normal, () => _ = ExecuteGlobalHotkeyAsync(hotkeyInfo));
        }
        else
        {
            _ = ExecuteGlobalHotkeyAsync(hotkeyInfo);
        }
    }

    private async Task ExecuteGlobalHotkeyAsync(GlobalHotkeyInfo hotkeyInfo)
    {
        try
        {
            await hotkeyInfo.ExecuteAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error while executing global hotkey '{hotkeyInfo}'");
        }
    }

    /// <summary>
    /// Starts capturing global hotkeys in AdminHelper without triggering registered global hotkeys.
    /// </summary>
    public void StartGlobalHotkeyRecording() => _globalHotkeyService.SetRecordingMode(true);

    /// <summary>
    /// Stops capturing global hotkeys in AdminHelper and resumes normal triggering.
    /// </summary>
    public void StopGlobalHotkeyRecording() => _globalHotkeyService.SetRecordingMode(false);

    /// <summary>
    /// Temporarily pauses or resumes global hotkey triggering (e.g. while recording an app/result hotkey).
    /// </summary>
    public void SetGlobalHotkeysPaused(bool paused) => _globalHotkeyService.SetPaused(paused);

    /// <summary>
    /// Attaches runtime handlers to a built-in core <see cref="AppHotkeyInfo"/>.
    /// </summary>
    public void BindCoreAppHotkey(
        string hotkeyId,
        Action? onTriggered = null,
        Func<ValueTask>? onTriggeredAsync = null,
        Func<Hotkey, bool>? canExecute = null)
    {
        lock (_lock)
        {
            if (!_allHotkeys.TryGetValue(hotkeyId, out RegisteredHotkey? entry)
                || entry.Info is not AppHotkeyInfo appInfo)
            {
                throw new KeyNotFoundException($"Core app hotkey '{hotkeyId}' not registered");
            }

            appInfo.OnHotkeyTriggered = onTriggered;
            appInfo.OnHotkeyTriggeredAsync = onTriggeredAsync;
            appInfo.CanExecute = canExecute;
        }
    }

    /// <summary>
    /// Checks whether the given hotkey can be assigned to the registered hotkey with <paramref name="hotkeyId"/>.
    /// </summary>
    public bool IsHotkeyAvailable(string hotkeyId, Hotkey hotkey, [NotNullWhen(false)] out string? reason)
    {
        lock (_lock)
        {
            if (!_allHotkeys.TryGetValue(hotkeyId, out RegisteredHotkey? entry))
            {
                reason = $"Hotkey '{hotkeyId}' is not registered";
                return false;
            }

            return IsHotkeyAvailableNoLock(entry, hotkey, out reason);
        }
    }

    private bool IsHotkeyAvailableNoLock(RegisteredHotkey entry, Hotkey hotkey, [NotNullWhen(false)] out string? reason)
    {
        if (!hotkey.IsValid)
        {
            reason = "Invalid hotkey";
            return false;
        }

        switch (entry.Info)
        {
            case GlobalHotkeyInfo:
                if (!hotkey.IsValidGlobalHotkey)
                {
                    reason = "Global hotkeys must contain at least one modifier (Ctrl, Alt, Shift, or Win) or be a touchpad gesture";
                    return false;
                }
                break;

            case AppHotkeyInfo or ResultHotkeyInfo:
                if (!hotkey.IsSafeForAppOrResultHotkey(out reason))
                    return false;
                break;
        }

        RegisteredHotkey? conflicting = FindConflictingEntryNoLock(entry, hotkey);
        if (conflicting is not null)
        {
            reason = conflicting.PluginName is not null
                ? $"Hotkey already used by \"{conflicting.Info.Name}\" ({conflicting.PluginName})"
                : $"Hotkey already used by \"{conflicting.Info.Name}\"";
            return false;
        }

        reason = null;
        return true;
    }

    private RegisteredHotkey? FindConflictingEntryNoLock(RegisteredHotkey candidate, Hotkey hotkey)
    {
        static bool IsOther(RegisteredHotkey? existing, RegisteredHotkey candidate)
            => existing is not null && !ReferenceEquals(existing, candidate);

        if (_enabledGlobalHotkeys.TryGetValue(hotkey, out RegisteredHotkey? global) && IsOther(global, candidate))
            return global;

        if (_fixedAppHotkeys.TryGetValue(hotkey, out RegisteredHotkey? fixedApp))
            return fixedApp;

        if (_enabledAppHotkeys.TryGetValue(hotkey, out RegisteredHotkey? app) && IsOther(app, candidate))
            return app;

        if (candidate.Info is ResultHotkeyInfo)
        {
            if (candidate.PluginId is not null
                && _enabledResultHotkeys.TryGetValue(candidate.PluginId, out var pluginMap)
                && pluginMap.TryGetValue(hotkey, out RegisteredHotkey? samePluginResult)
                && IsOther(samePluginResult, candidate))
            {
                return samePluginResult;
            }
        }
        else
        {
            foreach (var pluginMap in _enabledResultHotkeys.Values)
            {
                if (pluginMap.TryGetValue(hotkey, out RegisteredHotkey? resultEntry) && IsOther(resultEntry, candidate))
                    return resultEntry;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the configured hotkey for <paramref name="hotkeyInfo"/>, or <see langword="default"/> if disabled.
    /// </summary>
    private Hotkey ResolveConfiguredHotkey(HotkeyInfo hotkeyInfo)
    {
        if (_settings.Hotkeys.TryGetValue(hotkeyInfo.Id, out string? userHotkey))
        {
            userHotkey = userHotkey?.Trim();
            if (string.IsNullOrEmpty(userHotkey) && hotkeyInfo.CanBeDisabled)
                return default;

            if (!string.IsNullOrEmpty(userHotkey) && Hotkey.TryParse(userHotkey, out Hotkey parsed))
                return parsed;

            _logger.LogError($"Invalid saved hotkey '{userHotkey}' for {hotkeyInfo}. Falling back to default");
        }

        if (!hotkeyInfo.DefaultHotkey.IsValid)
        {
            if (hotkeyInfo.DefaultHotkey != default)
                _logger.LogError($"The default hotkey for {hotkeyInfo} is invalid: {hotkeyInfo.DefaultHotkey}");
            return default;
        }

        return hotkeyInfo.DefaultHotkey;
    }

    public HotkeyConflict? RegisterHotkey(HotkeyInfo hotkeyInfo, PluginMetadata? plugin = null)
    {
        HotkeyConflict? conflict = RegisterHotkeyInternal(hotkeyInfo, plugin, syncGlobalService: true);
        HotkeysChanged?.Invoke();
        return conflict;
    }

    public IReadOnlyList<HotkeyConflict> RegisterPluginHotkeys(PluginMetadata plugin, IEnumerable<HotkeyInfo> hotkeys)
    {
        List<HotkeyConflict> conflicts = [];
        bool anyGlobal = false;

        foreach (HotkeyInfo hotkeyInfo in hotkeys)
        {
            if (hotkeyInfo is GlobalHotkeyInfo)
                anyGlobal = true;

            HotkeyConflict? conflict = RegisterHotkeyInternal(hotkeyInfo, plugin, syncGlobalService: false);
            if (conflict is not null)
                conflicts.Add(conflict);
        }

        if (anyGlobal)
            SyncGlobalHotkeys();

        HotkeysChanged?.Invoke();
        return conflicts;
    }

    private HotkeyConflict? RegisterHotkeyInternal(HotkeyInfo hotkeyInfo, PluginMetadata? plugin, bool syncGlobalService)
    {
        if (hotkeyInfo is ResultHotkeyInfo && plugin is null)
        {
            _logger.LogError($"Failed to register result hotkey '{hotkeyInfo.Id}': plugin metadata is required");
            return null;
        }

        if (plugin is not null && hotkeyInfo is AppHotkeyInfo { FixedHotkey.IsValid: true } or AppHotkeyInfo { NavigationAction: not null })
        {
            _logger.LogError($"Failed to register hotkey '{hotkeyInfo.Id}': plugins cannot register fixed or navigation hotkeys");
            return null;
        }

        bool isPluginEnabled = plugin is null || !plugin.Disabled;
        RegisteredHotkey entry = new(plugin?.ID, plugin?.Name, hotkeyInfo, isPluginEnabled);

        Hotkey desiredHotkey;
        Hotkey assignedHotkey = default;
        HotkeyConflict? conflict = null;
        bool activatedGlobal = false;

        lock (_lock)
        {
            if (!_allHotkeys.TryAdd(hotkeyInfo.Id, entry))
            {
                _logger.LogError($"Failed to register hotkey '{hotkeyInfo.Id}': ID already registered");
                return null;
            }

            _orderedHotkeys.Add(entry);

            if (hotkeyInfo is AppHotkeyInfo { FixedHotkey.IsValid: true } fixedAppInfo)
                _fixedAppHotkeys[fixedAppInfo.FixedHotkey] = entry;

            desiredHotkey = ResolveConfiguredHotkey(hotkeyInfo);
            if (hotkeyInfo is AppHotkeyInfo { FixedHotkey.IsValid: true } fixedInfo
                && desiredHotkey == fixedInfo.FixedHotkey)
            {
                // Ignore legacy saved bindings that match the built-in fixed primary key
                desiredHotkey = default;
            }

            if (desiredHotkey.IsValid)
            {
                if (!isPluginEnabled)
                {
                    // Keep configured hotkey visible in Settings while plugin is disabled, without activating it
                    assignedHotkey = desiredHotkey;
                }
                else if (IsHotkeyAvailableNoLock(entry, desiredHotkey, out string? reason))
                {
                    ActivateEntryNoLock(entry, desiredHotkey);
                    assignedHotkey = desiredHotkey;
                    activatedGlobal = hotkeyInfo is GlobalHotkeyInfo;
                }
                else
                {
                    _logger.LogError($"Failed to activate hotkey '{hotkeyInfo}' ({desiredHotkey}): {reason}");
                    conflict = new HotkeyConflict(hotkeyInfo.Id, hotkeyInfo.Name, plugin?.Name, desiredHotkey, reason);
                }
            }
        }

        SetHotkeyProperty(hotkeyInfo, assignedHotkey);

        if (syncGlobalService && activatedGlobal)
            SyncGlobalHotkeys();

        return conflict;
    }

    /// <summary>
    /// Activates or deactivates all hotkeys registered by a plugin without erasing the user's saved bindings.
    /// </summary>
    public IReadOnlyList<HotkeyConflict> SetPluginHotkeysEnabled(string pluginId, bool enabled)
    {
        List<HotkeyConflict> conflicts = [];
        List<(HotkeyInfo Info, Hotkey Value)> propertyUpdates = [];
        bool globalChanged = false;

        lock (_lock)
        {
            foreach (RegisteredHotkey entry in _orderedHotkeys)
            {
                if (!string.Equals(entry.PluginId, pluginId, StringComparison.Ordinal))
                    continue;

                if (entry.IsPluginEnabled == enabled)
                    continue;

                entry.IsPluginEnabled = enabled;

                if (!enabled)
                {
                    if (entry.ActiveHotkey != default)
                    {
                        DeactivateEntryNoLock(entry);
                        if (entry.Info is GlobalHotkeyInfo)
                            globalChanged = true;
                    }
                }
                else
                {
                    Hotkey desired = entry.Info.Hotkey.IsValid
                        ? entry.Info.Hotkey
                        : ResolveConfiguredHotkey(entry.Info);

                    if (!desired.IsValid)
                        continue;

                    if (IsHotkeyAvailableNoLock(entry, desired, out string? reason))
                    {
                        ActivateEntryNoLock(entry, desired);
                        propertyUpdates.Add((entry.Info, desired));
                        if (entry.Info is GlobalHotkeyInfo)
                            globalChanged = true;
                    }
                    else
                    {
                        _logger.LogError($"Failed to re-enable hotkey '{entry.Info}' ({desired}): {reason}");
                        propertyUpdates.Add((entry.Info, default));
                        conflicts.Add(new HotkeyConflict(entry.Info.Id, entry.Info.Name, entry.PluginName, desired, reason));
                    }
                }
            }
        }

        foreach (var (info, value) in propertyUpdates)
            SetHotkeyProperty(info, value);

        if (globalChanged)
            SyncGlobalHotkeys();

        HotkeysChanged?.Invoke();
        return conflicts;
    }

    public void UnregisterHotkey(string hotkeyId, bool removeSavedBinding = false)
    {
        bool globalChanged = false;
        bool shouldSaveSettings = false;
        HotkeyInfo? removedInfo = null;

        lock (_lock)
        {
            if (removeSavedBinding && _settings.Hotkeys.Remove(hotkeyId))
                shouldSaveSettings = true;

            if (!_allHotkeys.Remove(hotkeyId, out RegisteredHotkey? entry))
            {
                _logger.LogError($"Cannot unregister non-registered hotkey '{hotkeyId}'");
            }
            else
            {
                _orderedHotkeys.Remove(entry);

                if (entry.Info is AppHotkeyInfo { FixedHotkey.IsValid: true } fixedAppInfo)
                    _fixedAppHotkeys.Remove(fixedAppInfo.FixedHotkey);

                if (entry.ActiveHotkey != default)
                {
                    DeactivateEntryNoLock(entry);
                    if (entry.Info is GlobalHotkeyInfo)
                        globalChanged = true;
                }

                removedInfo = entry.Info;
            }
        }

        if (shouldSaveSettings)
            _settings.Save();

        if (removedInfo is null)
            return;

        SetHotkeyProperty(removedInfo, default);

        if (globalChanged)
            SyncGlobalHotkeys();

        HotkeysChanged?.Invoke();
    }

    /// <summary>
    /// Unregisters all hotkeys belonging to the specified plugin while keeping any saved user bindings intact.
    /// </summary>
    public void UnregisterPluginHotkeys(string pluginId)
    {
        bool globalChanged = false;
        List<HotkeyInfo> removedInfos = [];

        lock (_lock)
        {
            for (int i = _orderedHotkeys.Count - 1; i >= 0; i--)
            {
                RegisteredHotkey entry = _orderedHotkeys[i];
                if (!string.Equals(entry.PluginId, pluginId, StringComparison.Ordinal))
                    continue;

                _orderedHotkeys.RemoveAt(i);
                _allHotkeys.Remove(entry.Info.Id);

                if (entry.ActiveHotkey != default)
                {
                    DeactivateEntryNoLock(entry);
                    if (entry.Info is GlobalHotkeyInfo)
                        globalChanged = true;
                }

                removedInfos.Add(entry.Info);
            }
        }

        if (removedInfos.Count == 0)
            return;

        foreach (HotkeyInfo info in removedInfos)
            SetHotkeyProperty(info, default);

        if (globalChanged)
            SyncGlobalHotkeys();

        HotkeysChanged?.Invoke();
    }

    public bool UpdateHotkey(string hotkeyId, Hotkey newHotkey, out string? errorReason)
    {
        bool globalChanged = false;
        bool shouldSaveSettings = false;
        HotkeyInfo? updatedInfo = null;

        lock (_lock)
        {
            if (!_allHotkeys.TryGetValue(hotkeyId, out RegisteredHotkey? entry))
            {
                errorReason = $"Hotkey '{hotkeyId}' is not registered";
                _logger.LogError($"Cannot update non-registered hotkey '{hotkeyId}'");
                return false;
            }

            bool disabling = newHotkey == default;

            if (entry.Info.Hotkey == newHotkey && (!entry.IsPluginEnabled || entry.ActiveHotkey == newHotkey))
            {
                errorReason = null;
                return true;
            }

            if (disabling)
            {
                if (!entry.Info.CanBeDisabled)
                {
                    errorReason = "This hotkey cannot be disabled";
                    _logger.LogError($"Tried to disable non-disablable hotkey '{entry.Info}'");
                    return false;
                }
            }
            else if (!IsHotkeyAvailableNoLock(entry, newHotkey, out string? reason))
            {
                errorReason = reason;
                _logger.LogError($"Cannot update hotkey '{entry.Info}' to '{newHotkey}': {reason}");
                return false;
            }

            if (entry.ActiveHotkey != default)
            {
                DeactivateEntryNoLock(entry);
                if (entry.Info is GlobalHotkeyInfo)
                    globalChanged = true;
            }

            updatedInfo = entry.Info;

            if (!disabling && entry.IsPluginEnabled)
            {
                ActivateEntryNoLock(entry, newHotkey);
                if (entry.Info is GlobalHotkeyInfo)
                    globalChanged = true;
            }

            // Persist user customization (omit entry when it matches default to keep Settings.json clean)
            if (newHotkey == entry.Info.DefaultHotkey)
                _settings.Hotkeys.Remove(hotkeyId);
            else
                _settings.Hotkeys[hotkeyId] = disabling ? string.Empty : newHotkey.ToString();

            shouldSaveSettings = true;
        }

        if (updatedInfo is not null)
            SetHotkeyProperty(updatedInfo, newHotkey);

        if (shouldSaveSettings)
            _settings.Save();

        if (globalChanged)
            SyncGlobalHotkeys();

        errorReason = null;
        return true;
    }

    private void ActivateEntryNoLock(RegisteredHotkey entry, Hotkey hotkey)
    {
        entry.ActiveHotkey = hotkey;

        switch (entry.Info)
        {
            case GlobalHotkeyInfo:
                _enabledGlobalHotkeys[hotkey] = entry;
                break;

            case AppHotkeyInfo:
                _enabledAppHotkeys[hotkey] = entry;
                break;

            case ResultHotkeyInfo:
                if (!_enabledResultHotkeys.TryGetValue(entry.PluginId!, out var pluginMap))
                {
                    pluginMap = [];
                    _enabledResultHotkeys[entry.PluginId!] = pluginMap;
                }
                pluginMap[hotkey] = entry;
                break;

            default:
                throw new InvalidOperationException($"Unknown hotkey type: {entry.Info.GetType().Name}");
        }
    }

    private void DeactivateEntryNoLock(RegisteredHotkey entry)
    {
        Hotkey previous = entry.ActiveHotkey;
        if (previous == default)
            return;

        entry.ActiveHotkey = default;

        switch (entry.Info)
        {
            case GlobalHotkeyInfo:
                _enabledGlobalHotkeys.Remove(previous);
                break;

            case AppHotkeyInfo:
                _enabledAppHotkeys.Remove(previous);
                break;

            case ResultHotkeyInfo:
                if (entry.PluginId is not null
                    && _enabledResultHotkeys.TryGetValue(entry.PluginId, out var pluginMap))
                {
                    pluginMap.Remove(previous);
                    if (pluginMap.Count == 0)
                        _enabledResultHotkeys.Remove(entry.PluginId);
                }
                break;

            default:
                throw new InvalidOperationException($"Unknown hotkey type: {entry.Info.GetType().Name}");
        }
    }

    private void SyncGlobalHotkeys()
    {
        Hotkey[] snapshot;
        lock (_lock)
        {
            snapshot = [.. _enabledGlobalHotkeys.Keys];
        }

        try
        {
            _globalHotkeyService.SetRegisteredHotkeys(snapshot);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Failed to synchronize registered global hotkeys with AdminHelper");
        }
    }

    /// <summary>
    /// Resolves a pressed <see cref="Hotkey"/> into a built-in <see cref="NavigationAction"/>,
    /// matching either its fixed primary key or a user-configured extra hotkey.
    /// </summary>
    public bool TryResolveNavigation(Hotkey pressed, out NavigationAction action, out bool isFixed)
    {
        if (!pressed.IsValid || pressed.MainKey == Key.None)
        {
            action = default;
            isFixed = false;
            return false;
        }

        if (NavigationHotkeys.TryMatchPrimary(pressed, out action))
        {
            isFixed = true;
            return true;
        }

        lock (_lock)
        {
            if (_enabledAppHotkeys.TryGetValue(pressed, out RegisteredHotkey? entry)
                && entry.Info is AppHotkeyInfo { NavigationAction: { } navAction })
            {
                action = navAction;
                isFixed = false;
                return true;
            }
        }

        action = default;
        isFixed = false;
        return false;
    }

    /// <summary>
    /// Attempts to handle a key press inside Flow Launcher's main window by matching registered
    /// Result or App hotkeys.
    /// </summary>
    /// <returns>True if the key event was consumed and should be marked handled.</returns>
    public bool TryHandleKeyDown(
        Hotkey pressedHotkey,
        Result? selectedResult,
        string? selectedPluginId,
        Func<ActionContext> createActionContext,
        Action hideWindow)
    {
        if (!pressedHotkey.IsValid || pressedHotkey.MainKey == Key.None)
            return false;

        ResultHotkeyInfo? matchedResultHotkey = null;
        AppHotkeyInfo? matchedAppHotkey = null;

        lock (_lock)
        {
            if (selectedResult is not null
                && selectedPluginId is not null
                && _enabledResultHotkeys.TryGetValue(selectedPluginId, out var pluginMap)
                && pluginMap.TryGetValue(pressedHotkey, out RegisteredHotkey? resultEntry))
            {
                matchedResultHotkey = (ResultHotkeyInfo)resultEntry.Info;
            }
            else if (_fixedAppHotkeys.TryGetValue(pressedHotkey, out RegisteredHotkey? fixedEntry))
            {
                matchedAppHotkey = (AppHotkeyInfo)fixedEntry.Info;
            }
            else if (_enabledAppHotkeys.TryGetValue(pressedHotkey, out RegisteredHotkey? appEntry))
            {
                matchedAppHotkey = (AppHotkeyInfo)appEntry.Info;
            }
        }

        if (matchedResultHotkey is not null && selectedResult is not null)
        {
            // Hybrid Option C: per-result handler takes precedence over the plugin's shared handler
            if (selectedResult.HotkeyActions is { } actions
                && actions.TryGetValue(matchedResultHotkey.Id, out ResultHotkeyHandler perResultHandler)
                && perResultHandler.HasHandler)
            {
                ActionContext context = createActionContext();
                InvokeResultHotkey(matchedResultHotkey, perResultHandler, context, hideWindow);
                return true;
            }

            if (matchedResultHotkey.HasHandler && SafeCanExecuteResult(matchedResultHotkey, selectedResult))
            {
                ActionContext context = createActionContext();
                InvokeResultHotkey(matchedResultHotkey, selectedResult, context, hideWindow);
                return true;
            }

            return false;
        }

        if (matchedAppHotkey is not null)
        {
            if (!matchedAppHotkey.HasHandler || !SafeCanExecuteApp(matchedAppHotkey, pressedHotkey))
                return false;

            InvokeAppHotkey(matchedAppHotkey);
            return true;
        }

        return false;
    }

    private void InvokeResultHotkey(
        ResultHotkeyInfo hotkeyInfo,
        ResultHotkeyHandler perResultHandler,
        ActionContext context,
        Action hideWindow)
    {
        try
        {
            ValueTask<bool> task = perResultHandler.ExecuteAsync(context);
            if (task.IsCompletedSuccessfully)
            {
                if (task.Result)
                    hideWindow();
            }
            else
            {
                _ = AwaitResultHotkeyAsync(hotkeyInfo, task, hideWindow);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error while executing result hotkey '{hotkeyInfo}'");
        }
    }

    private void InvokeResultHotkey(
        ResultHotkeyInfo hotkeyInfo,
        Result selectedResult,
        ActionContext context,
        Action hideWindow)
    {
        try
        {
            ValueTask<bool> task = hotkeyInfo.ExecuteAsync(selectedResult, context);
            if (task.IsCompletedSuccessfully)
            {
                if (task.Result)
                    hideWindow();
            }
            else
            {
                _ = AwaitResultHotkeyAsync(hotkeyInfo, task, hideWindow);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error while executing result hotkey '{hotkeyInfo}'");
        }
    }

    private async Task AwaitResultHotkeyAsync(ResultHotkeyInfo hotkeyInfo, ValueTask<bool> task, Action hideWindow)
    {
        try
        {
            if (await task)
                hideWindow();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error while executing result hotkey '{hotkeyInfo}'");
        }
    }

    private void InvokeAppHotkey(AppHotkeyInfo hotkeyInfo)
    {
        try
        {
            ValueTask task = hotkeyInfo.ExecuteAsync();
            if (!task.IsCompletedSuccessfully)
                _ = AwaitAppHotkeyAsync(hotkeyInfo, task);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error while executing app hotkey '{hotkeyInfo}'");
        }
    }

    private async Task AwaitAppHotkeyAsync(AppHotkeyInfo hotkeyInfo, ValueTask task)
    {
        try
        {
            await task;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error while executing app hotkey '{hotkeyInfo}'");
        }
    }

    private bool SafeCanExecuteResult(ResultHotkeyInfo hotkeyInfo, Result result)
    {
        if (hotkeyInfo.CanExecute is null)
            return true;

        try
        {
            return hotkeyInfo.CanExecute(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error in CanExecute for result hotkey '{hotkeyInfo}'");
            return false;
        }
    }

    private bool SafeCanExecuteApp(AppHotkeyInfo hotkeyInfo, Hotkey pressedHotkey)
    {
        if (hotkeyInfo.CanExecute is null)
            return true;

        try
        {
            return hotkeyInfo.CanExecute(pressedHotkey);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error in CanExecute for app hotkey '{hotkeyInfo}'");
            return false;
        }
    }

    /// <summary>
    /// Gets the hotkey information for the given hotkey ID.
    /// </summary>
    /// <exception cref="KeyNotFoundException"/>
    public HotkeyInfo GetHotkeyInformation(string id)
    {
        if (TryGetHotkeyInformation(id, out HotkeyInfo? info))
            return info;

        throw new KeyNotFoundException($"Hotkey '{id}' not registered");
    }

    public bool TryGetHotkeyInformation(string id, [NotNullWhen(true)] out HotkeyInfo? info)
    {
        lock (_lock)
        {
            if (_allHotkeys.TryGetValue(id, out RegisteredHotkey? entry))
            {
                info = entry.Info;
                return true;
            }
        }

        info = null;
        return false;
    }

    public IReadOnlyList<GlobalHotkeyInfo> GetCoreGlobalHotkeys()
    {
        lock (_lock)
        {
            List<GlobalHotkeyInfo> list = [];
            foreach (RegisteredHotkey entry in _orderedHotkeys)
            {
                if (entry.PluginId is null && entry.Info is GlobalHotkeyInfo globalInfo)
                    list.Add(globalInfo);
            }
            return list;
        }
    }

    public IReadOnlyList<AppHotkeyInfo> GetCoreAppHotkeys()
    {
        lock (_lock)
        {
            List<AppHotkeyInfo> list = [];
            foreach (RegisteredHotkey entry in _orderedHotkeys)
            {
                if (entry.PluginId is null && entry.Info is AppHotkeyInfo appInfo)
                    list.Add(appInfo);
            }
            return list;
        }
    }

    public IReadOnlyList<HotkeyInfo> GetPluginHotkeys(string pluginId)
    {
        lock (_lock)
        {
            List<HotkeyInfo> list = [];
            foreach (RegisteredHotkey entry in _orderedHotkeys)
            {
                if (string.Equals(entry.PluginId, pluginId, StringComparison.Ordinal))
                    list.Add(entry.Info);
            }
            return list;
        }
    }

    private static void SetHotkeyProperty(HotkeyInfo info, Hotkey value)
    {
        if (info.Hotkey == value)
            return;

        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            if (dispatcher.HasShutdownStarted)
                return;

            try
            {
                dispatcher.Invoke(() => info.Hotkey = value);
            }
            catch (TaskCanceledException)
            {
            }
        }
        else
        {
            info.Hotkey = value;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, true))
            return;

        _settings.PropertyChanged -= OnSettingsPropertyChanged;
        _globalHotkeyService.OnHotkeyTriggered -= OnGlobalHotkeyTriggered;
        _globalHotkeyService.OnHotkeyRecorded -= HandleGlobalHotkeyRecorded;
        _globalHotkeyService.Dispose();
    }
}

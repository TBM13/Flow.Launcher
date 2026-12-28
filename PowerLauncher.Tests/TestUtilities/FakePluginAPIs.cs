using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.Hotkeys;
using PowerLauncher.PluginSDK.Plugins;

namespace PowerLauncher.Tests.TestUtilities;

internal sealed class FakeLauncherAPI : ILauncherAPI
{
    public bool IsLauncherWindowVisible { get; set; }
    public HashSet<string>? ActiveQueryPluginIds { get; set; }
    public string? LastChangedQuery { get; private set; }
    public int ShowLauncherWindowCalls { get; private set; }
    public int HideLauncherWindowCalls { get; private set; }
    public int ReQueryCalls { get; private set; }
    public int OpenSettingsCalls { get; private set; }
    public int SaveAllSettingsCalls { get; private set; }
    public int RestartAppCalls { get; private set; }

    public bool IsPluginActiveInCurrentQuery(string pluginId)
        => ActiveQueryPluginIds?.Contains(pluginId) ?? false;

    public void ShowLauncherWindow()
    {
        ShowLauncherWindowCalls++;
        IsLauncherWindowVisible = true;
    }

    public void HideLauncherWindow()
    {
        HideLauncherWindowCalls++;
        IsLauncherWindowVisible = false;
    }

    public void ChangeQuery(string query, bool requery = false) => LastChangedQuery = query;
    public void ReQuery(bool reselect = true) => ReQueryCalls++;
    public void OpenSettings() => OpenSettingsCalls++;
    public void SaveAllSettings() => SaveAllSettingsCalls++;
    public void RestartApp() => RestartAppCalls++;
}

internal sealed class FakeNotificationAPI : INotificationAPI
{
    public List<(string Title, string SubTitle, string IconPath, bool IsError)> Messages { get; } = [];

    public void Show(string title, string subTitle = "", string iconPath = "")
        => Messages.Add((title, subTitle, iconPath, false));

    public void ShowWithButton(string title, string buttonText, Action buttonAction, string subTitle = "", string iconPath = "")
        => Messages.Add((title, subTitle, iconPath, false));

    public void ShowError(string title, string subTitle = "")
        => Messages.Add((title, subTitle, string.Empty, true));

    public void ShowErrorWithButton(string title, string buttonText, Action buttonAction, string subTitle = "")
        => Messages.Add((title, subTitle, string.Empty, true));
}

internal sealed class FakeClipboardAPI : IClipboardAPI
{
    public List<(string Text, bool DirectCopy, bool ShowNotification)> CopiedTexts { get; } = [];
    public int SimulatePasteCalls { get; private set; }

    public void Copy(string text, bool directCopy = false, bool showDefaultNotification = true)
        => CopiedTexts.Add((text, directCopy, showDefaultNotification));

    public void SimulatePaste() => SimulatePasteCalls++;
}

internal sealed class FakeStorageAPI : IStorageAPI
{
    private readonly Dictionary<Type, object> _settings = [];
    private readonly Dictionary<(string, string, Type), object> _caches = [];

    public int SaveSettingsCalls { get; private set; }
    public int SaveCacheCalls { get; private set; }

    public FakeStorageAPI WithSettings<T>(T instance) where T : class
    {
        _settings[typeof(T)] = instance;
        return this;
    }

    public T LoadSettings<T>() where T : class, new()
    {
        if (_settings.TryGetValue(typeof(T), out object? existing))
            return (T)existing;

        T created = new();
        _settings[typeof(T)] = created;
        return created;
    }

    public void SaveSettings<T>() where T : class, new() => SaveSettingsCalls++;

    public Task<T> LoadCacheAsync<T>(string cacheName, string cacheDirectory) where T : class, new()
    {
        var key = (cacheName, cacheDirectory, typeof(T));
        if (_caches.TryGetValue(key, out object? existing))
            return Task.FromResult((T)existing);

        T created = new();
        _caches[key] = created;
        return Task.FromResult(created);
    }

    public void SaveCache<T>(string cacheName, string cacheDirectory) where T : class, new() => SaveCacheCalls++;
}

internal sealed class FakeHotkeyAPI : IHotkeyAPI
{
    public List<(string PluginId, HotkeyInfo Hotkey)> RegisteredHotkeys { get; } = [];
    public List<(string HotkeyId, bool RemoveSavedBinding)> UnregisteredHotkeys { get; } = [];
    public Dictionary<string, Hotkey> AssignedHotkeys { get; } = new(StringComparer.Ordinal);

    public void Register(string pluginId, HotkeyInfo hotkeyInfo)
        => RegisteredHotkeys.Add((pluginId, hotkeyInfo));

    public void Unregister(string hotkeyId, bool removeSavedBinding = false)
        => UnregisteredHotkeys.Add((hotkeyId, removeSavedBinding));

    public Hotkey GetHotkey(string hotkeyId)
        => AssignedHotkeys.TryGetValue(hotkeyId, out Hotkey hk) ? hk : default;

    public bool TryResolveNavigation(Hotkey pressed, out NavigationAction action, out bool isFixed)
        => NavigationHotkeys.TryMatch(pressed, GetHotkey, out action, out isFixed);
}

internal sealed class FakePluginAPI : IPluginAPI
{
    public List<PluginMetadata> InitializedPlugins { get; } = [];

    public IReadOnlyList<PluginMetadata> GetAllInitializedPlugins(bool includeFailed = false)
        => InitializedPlugins;
}

internal sealed class FakeInputCaptureAPI : IInputCaptureAPI
{
    private Action<CapturedMouseButtonEvent>? _onMouseButton;
    private Action<CapturedMouseWheelEvent>? _onMouseWheel;
    private Action<CapturedKeyEvent>? _onKeyDown;
    private Action? _onCancelled;

    public bool IsCapturing { get; private set; }
    public bool Disposed { get; private set; }
    public bool ThrowOnStart { get; init; }
    public InputCaptureOptions LastOptions { get; private set; }
    public List<InputCaptureOptions> OptionsHistory { get; } = [];
    public List<(int Dx, int Dy)> CursorMoves { get; } = [];

    public void MoveCursor(int dx, int dy) => CursorMoves.Add((dx, dy));

    public IInputCaptureSession StartCapture(
        InputCaptureOptions options,
        Action<CapturedMouseButtonEvent>? onMouseButton = null,
        Action<CapturedMouseWheelEvent>? onMouseWheel = null,
        Action<CapturedKeyEvent>? onKeyDown = null,
        Action? onCancelled = null)
    {
        if (ThrowOnStart)
            throw new InvalidOperationException("Simulated capture start failure");

        LastOptions = options;
        OptionsHistory.Add(options);
        _onMouseButton = onMouseButton;
        _onMouseWheel = onMouseWheel;
        _onKeyDown = onKeyDown;
        _onCancelled = onCancelled;
        IsCapturing = true;
        Disposed = false;

        return new Handle(this);
    }

    public void RaiseMouseButton(CapturedMouseButton button, bool isDown, int x, int y)
        => _onMouseButton?.Invoke(new CapturedMouseButtonEvent(button, isDown, x, y));

    public void RaiseWheel(int delta, int x = 0, int y = 0)
        => _onMouseWheel?.Invoke(new CapturedMouseWheelEvent(delta, x, y));

    public void RaiseKeyDown(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers = System.Windows.Input.ModifierKeys.None)
        => _onKeyDown?.Invoke(new CapturedKeyEvent(key, modifiers));

    public void RaiseCancelled()
    {
        Action? cancel = _onCancelled;
        Stop();
        cancel?.Invoke();
    }

    private void Stop()
    {
        IsCapturing = false;
        Disposed = true;
        _onMouseButton = null;
        _onMouseWheel = null;
        _onKeyDown = null;
        _onCancelled = null;
    }

    private void UpdateOptions(InputCaptureOptions options)
    {
        if (!IsCapturing)
            return;

        LastOptions = options;
        OptionsHistory.Add(options);
    }

    private sealed class Handle(FakeInputCaptureAPI owner) : IInputCaptureSession
    {
        private int _disposed;

        public void UpdateOptions(InputCaptureOptions options)
        {
            if (Volatile.Read(ref _disposed) == 0)
                owner.UpdateOptions(options);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.Stop();
        }
    }
}

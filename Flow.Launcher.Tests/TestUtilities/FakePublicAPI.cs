using Flow.Launcher.Core.Settings;
using Flow.Launcher.Core.Text;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Tests.TestUtilities;

internal sealed class FakePublicAPI : IPublicAPI
{
    private readonly Dictionary<Type, object> _jsonSettings = [];
    private readonly Dictionary<(string, string, Type), object> _binaryCaches = [];

    public FakePublicAPI(
        IStringMatcher? stringMatcher = null,
        IImageLoader? imageLoader = null)
    {
        StringMatcher = stringMatcher ?? new StringMatcher(SearchPrecision.Regular);
        ImageLoader = imageLoader ?? new FakeImageLoader();
    }

    public IImageLoader ImageLoader { get; }
    public IStringMatcher StringMatcher { get; }

    public bool MainWindowVisible { get; set; }
    public int ShowMainWindowCalls { get; private set; }
    public int HideMainWindowCalls { get; private set; }
    public int OpenSettingDialogCalls { get; private set; }
    public int SaveAppAllSettingsCalls { get; private set; }
    public int SavePluginSettingsCalls { get; private set; }
    public int SaveSettingsCalls { get; private set; }
    public int RestartAppCalls { get; private set; }
    public List<(string Query, bool ReQuery)> ChangedQueries { get; } = [];
    public string? LastChangedQuery => ChangedQueries.Count > 0 ? ChangedQueries[^1].Query : null;
    public List<bool> ReQueryCalls { get; } = [];
    public List<(string Text, bool DirectCopy, bool ShowNotification)> CopiedTexts { get; } = [];
    public List<(string Title, string SubTitle, string IconPath, bool IsError)> Messages { get; } = [];
    public List<(string PluginId, HotkeyInfo Info)> RegisteredHotkeys { get; } = [];
    public List<(string HotkeyId, bool RemoveSavedBinding)> UnregisteredHotkeys { get; } = [];
    public List<PluginMetadata> InitializedPlugins { get; } = [];

    public void RegisterSettings<T>(T instance) where T : class
        => _jsonSettings[typeof(T)] = instance;

    public void ChangeQuery(string query, bool requery = false) => ChangedQueries.Add((query, requery));
    public void RestartApp() => RestartAppCalls++;
    public void CopyToClipboard(string text, bool directCopy = false, bool showDefaultNotification = true)
        => CopiedTexts.Add((text, directCopy, showDefaultNotification));
    public void SaveAppAllSettings() => SaveAppAllSettingsCalls++;
    public void SavePluginSettings() => SavePluginSettingsCalls++;
    public void ShowMsgError(string title, string subTitle = "") => Messages.Add((title, subTitle, string.Empty, true));
    public void ShowMsgErrorWithButton(string title, string buttonText, Action buttonAction, string subTitle = "")
        => Messages.Add((title, subTitle, string.Empty, true));
    public void ShowMsg(string title, string subTitle = "", string iconPath = "")
        => Messages.Add((title, subTitle, iconPath, false));
    public void ShowMsgWithButton(string title, string buttonText, Action buttonAction, string subTitle = "", string iconPath = "")
        => Messages.Add((title, subTitle, iconPath, false));

    public void ShowMainWindow()
    {
        ShowMainWindowCalls++;
        MainWindowVisible = true;
    }

    public void HideMainWindow()
    {
        HideMainWindowCalls++;
        MainWindowVisible = false;
    }

    public bool IsMainWindowVisible() => MainWindowVisible;
    public void OpenSettingDialog() => OpenSettingDialogCalls++;
    public IReadOnlyList<PluginMetadata> GetAllInitializedPlugins(bool includeFailed) => InitializedPlugins;
    public void AddActionKeyword(string pluginId, string newActionKeyword) { }
    public void RemoveActionKeyword(string pluginId, string oldActionKeyword) { }
    public bool ActionKeywordAssigned(string actionKeyword) => false;

    public void RegisterHotkey(string pluginId, HotkeyInfo hotkeyInfo)
        => RegisteredHotkeys.Add((pluginId, hotkeyInfo));

    public void UnregisterHotkey(string hotkeyId, bool removeSavedBinding = false)
        => UnregisteredHotkeys.Add((hotkeyId, removeSavedBinding));

    public T LoadSettingJsonStorage<T>() where T : class, new()
    {
        if (!_jsonSettings.TryGetValue(typeof(T), out object? existing))
        {
            existing = new T();
            _jsonSettings[typeof(T)] = existing;
        }

        return (T)existing;
    }

    public void SaveSettingJsonStorage<T>() where T : class, new() => SaveSettingsCalls++;
    public void ReQuery(bool reselect = true) => ReQueryCalls.Add(reselect);
    public void SavePluginCaches() { }

    public Task<T> LoadCacheBinaryStorageAsync<T>(string cacheName, string cacheDirectory) where T : class, new()
    {
        var key = (cacheName, cacheDirectory, typeof(T));
        if (!_binaryCaches.TryGetValue(key, out object? existing))
        {
            existing = new T();
            _binaryCaches[key] = existing;
        }

        return Task.FromResult((T)existing);
    }

    public void SaveCacheBinaryStorage<T>(string cacheName, string cacheDirectory) where T : class, new() { }
}

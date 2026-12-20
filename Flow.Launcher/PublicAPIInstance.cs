using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.DependencyInjection;
using Flow.Launcher.Core;
using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.Core.Storage;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.Settings;
using Flow.Launcher.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flow.Launcher;

public class PublicAPIInstance : IPublicAPI, IDisposable
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly PluginSDK.Logging.Logger<PublicAPIInstance> _logger;
    private readonly ISettingsAPI _settings;
    private readonly MainViewModel _mainVM;
    private readonly PluginManager _pluginManager;
    private readonly HotkeyManager _hotkeyManager;
    private readonly Notification _notification;
    private Window? _settingWindow;
    private readonly Lock _saveSettingsLock = new();
    private bool _disposed;

    public IImageLoader ImageLoader { get; }

    public IStringMatcher StringMatcher { get; }

    public PublicAPIInstance(ILoggerFactory loggerFactory,
        MainViewModel mainVM, ISettingsAPI settings,
        IImageLoader imageLoader, PluginManager pluginManager, HotkeyManager hotkeyManager,
        Notification notification, IStringMatcher stringMatcher)
    {
        _loggerFactory = loggerFactory;
        _logger = new(loggerFactory);
        _mainVM = mainVM;
        _settings = settings;
        _pluginManager = pluginManager;
        _hotkeyManager = hotkeyManager;
        _notification = notification;
        ImageLoader = imageLoader;
        StringMatcher = stringMatcher;

        IPublicAPI.Instance = this;
    }

    public void ChangeQuery(string query, bool requery = false)
    {
        _mainVM.ChangeQueryText(query, requery);
    }

    public void RestartApp()
    {
        _mainVM.Hide();
        App.App.RestartApp();
    }

    public void ShowMainWindow() => _mainVM.Show();

    public void HideMainWindow() => _mainVM.Hide();

    public bool IsMainWindowVisible() => _mainVM.MainWindowVisibilityStatus;

    public void SaveAppAllSettings()
    {
        lock (_saveSettingsLock)
        {
            _settings.Save();
            SavePluginSettings();
            SavePluginCaches();
            _mainVM.TrySave();
        }
    }

    public void ShowMsgError(string title, string subTitle = "") =>
        ShowMsg(title, subTitle, Constant.ErrorIcon, true);

    public void ShowMsgErrorWithButton(string title, string buttonText, Action buttonAction, string subTitle = "") =>
        ShowMsgWithButton(title, buttonText, buttonAction, subTitle, Constant.ErrorIcon, true);

    public void ShowMsg(string title, string subTitle = "", string iconPath = "") =>
        ShowMsg(title, subTitle, iconPath, true);

    public void ShowMsg(string title, string subTitle, string iconPath, bool useMainWindowAsOwner = true)
    {
        _notification.Show(title, subTitle, iconPath);
    }

    public void ShowMsgWithButton(string title, string buttonText, Action buttonAction, string subTitle = "", string iconPath = "") =>
        ShowMsgWithButton(title, buttonText, buttonAction, subTitle, iconPath, true);

    public void ShowMsgWithButton(string title, string buttonText, Action buttonAction, string subTitle, string iconPath, bool useMainWindowAsOwner = true)
    {
        _notification.ShowWithButton(title, buttonText, buttonAction, subTitle, iconPath);
    }

    public void OpenSettingDialog()
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            if (_settingWindow is null)
            {
                IServiceScope scope = Ioc.Default.CreateScope();
                _settingWindow = scope.ServiceProvider.GetRequiredService<SettingWindow>();

                EventHandler closedHandler = null!;
                closedHandler = (s, e) =>
                {
                    _settingWindow.Closed -= closedHandler;
                    _settingWindow = null;
                    scope.Dispose();
                };

                _settingWindow.Closed += closedHandler;
                _settingWindow.Show();
                return;
            }

            if (_settingWindow.WindowState == WindowState.Minimized)
                _settingWindow.WindowState = _settings.SettingWindowMaximized ? WindowState.Maximized : WindowState.Normal;
            _settingWindow.Activate();
            _settingWindow.Focus();
        });
    }

    public void CopyToClipboard(string stringToCopy, bool directCopy = false, bool showDefaultNotification = true)
    {
        if (string.IsNullOrEmpty(stringToCopy))
            return;

        if (!Application.Current.Dispatcher.CheckAccess())
        {
            Application.Current.Dispatcher.InvokeAsync(() =>
            {
                CopyToClipboard(stringToCopy, directCopy, showDefaultNotification);
            });
            return;
        }

        // Sometimes the clipboard is locked and cannot be accessed,
        // we need to retry a few times before giving up
        int retries = 6;

        bool isFile = File.Exists(stringToCopy);
        if (directCopy && (isFile || Directory.Exists(stringToCopy)))
        {
            StringCollection paths = [stringToCopy];
            while (retries-- > 0)
            {
                try
                {
                    Clipboard.SetFileDropList(paths);
                    if (showDefaultNotification)
                    {
                        ShowMsg(
                            $"Copy {(isFile ? "File" : "Folder")}",
                            "Completed successfully");
                    }
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"Failed to copy file/folder to clipboard, retries left: {retries}");
                    Thread.Sleep(50);
                }
            }
        }
        else
        {
            while (retries-- > 0)
            {
                try
                {
                    Clipboard.SetText(stringToCopy);
                    if (showDefaultNotification)
                        ShowMsg("Copy Text", "Completed successfully");

                    return;

                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"Failed to copy text to clipboard, retries left: {retries}");
                    Thread.Sleep(100);
                }
            }
        }

        ShowMsgError("Failed to copy");
    }

    public IReadOnlyList<PluginMetadata> GetAllPlugins() => _pluginManager.GetAllLoadedPlugins();

    public IReadOnlyList<PluginMetadata> GetAllInitializedPlugins(bool includeFailed) =>
        _pluginManager.GetAllInitializedPlugins(includeFailed);

    public void AddActionKeyword(string pluginId, string newActionKeyword) =>
        _pluginManager.AddActionKeyword(pluginId, newActionKeyword);

    public bool ActionKeywordAssigned(string actionKeyword) => _pluginManager.ActionKeywordRegistered(actionKeyword);

    public void RemoveActionKeyword(string pluginId, string oldActionKeyword) =>
        _pluginManager.RemoveActionKeyword(pluginId, oldActionKeyword);

    public void RegisterHotkey(string pluginId, HotkeyInfo hotkeyInfo)
    {
        PluginMetadata plugin = _pluginManager.GetPluginForId(pluginId)
            ?? throw new KeyNotFoundException($"Plugin with ID '{pluginId}' was not found.");

        HotkeyConflict? conflict = _hotkeyManager.RegisterHotkey(hotkeyInfo, plugin);
        if (conflict is not null)
        {
            ShowMsg(
                "Hotkey Conflict",
                $"{plugin.Name}: {conflict.HotkeyName} ({conflict.ConflictingHotkey.ToDisplayString()}) - {conflict.Reason}",
                string.Empty,
                false);
        }
    }

    public void UnregisterHotkey(string hotkeyId, bool removeSavedBinding = false) =>
        _hotkeyManager.UnregisterHotkey(hotkeyId, removeSavedBinding);

    private readonly ConcurrentDictionary<Type, ISavable> _pluginJsonStorages = new();

    public void SavePluginSettings()
    {
        foreach (var savable in _pluginJsonStorages.Values)
        {
            savable.TrySave();
        }
    }

    public T LoadSettingJsonStorage<T>() where T : class, new()
    {
        Type type = typeof(T);
        if (!_pluginJsonStorages.TryGetValue(type, out ISavable? value))
        {
            string assemblyName = type.Assembly.GetName().Name
                ?? throw new NullReferenceException("Plugin's assembly name was null");

            value = new JsonStorage<T>(
                _loggerFactory, Path.Combine(DataLocation.PluginSettingsDirectory, assemblyName, $"{type.Name}.json"));
            _pluginJsonStorages[type] = value;
        }

        return ((JsonStorage<T>)value).TryLoad();
    }

    public void SaveSettingJsonStorage<T>() where T : class, new()
    {
        Type type = typeof(T);
        if (!_pluginJsonStorages.TryGetValue(type, out ISavable? value))
        {
            string assemblyName = type.Assembly.GetName().Name
                ?? throw new NullReferenceException("Plugin's assembly name was null");

            value = new JsonStorage<T>(
                _loggerFactory, Path.Combine(DataLocation.PluginSettingsDirectory, assemblyName, $"{type.Name}.json"));
            _pluginJsonStorages[type] = value;
        }

        value.TrySave();
    }

    public void ReQuery(bool reselect = true) => _mainVM.ReQuery(reselect);

    private readonly ConcurrentDictionary<(string, string, Type), ISavable> _pluginBinaryStorages = new();

    public void SavePluginCaches()
    {
        foreach (var savable in _pluginBinaryStorages.Values)
        {
            savable.TrySave();
        }
    }

    public async Task<T> LoadCacheBinaryStorageAsync<T>(string cacheName, string cacheDirectory, T defaultData) where T : class, new()
    {
        Type type = typeof(T);
        if (!_pluginBinaryStorages.TryGetValue((cacheName, cacheDirectory, type), out ISavable? value))
        {
            value = new BinaryStorage<T>(
                _loggerFactory, Path.Combine(DataLocation.PluginCacheDirectory, cacheDirectory, $"{cacheName}.cache"));
            _pluginBinaryStorages[(cacheName, cacheDirectory, type)] = value;
        }

        return await ((BinaryStorage<T>)value).TryLoadAsync();
    }

    public void SaveCacheBinaryStorage<T>(string cacheName, string cacheDirectory) where T : class, new()
    {
        Type type = typeof(T);
        if (!_pluginBinaryStorages.TryGetValue((cacheName, cacheDirectory, type), out ISavable? value))
        {
            value = new BinaryStorage<T>(
                _loggerFactory, Path.Combine(DataLocation.PluginCacheDirectory, cacheDirectory, $"{cacheName}.cache"));
            _pluginBinaryStorages[(cacheName, cacheDirectory, type)] = value;
        }

        value.TrySave();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, true))
            return;

        SaveAppAllSettings();
    }
}

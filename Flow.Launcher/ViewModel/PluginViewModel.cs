using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;
using Flow.Launcher.Windows;
using PluginSettingsObj = Flow.Launcher.Core.UserSettings.Plugin;

namespace Flow.Launcher.ViewModel;

public partial class PluginViewModel : ObservableObject, IDisposable
{
    private readonly Logger<PluginViewModel> _logger;
    private readonly IImageLoader _imageLoader;
    private readonly HotkeyManager _hotkeyManager;
    private readonly INotificationAPI _notifications;
    private readonly PluginManager _pluginManager;
    private readonly PluginSettingsObj _pluginSettingsObj;
    private bool _disposed;

    public PluginMetadata PluginMetadata { get; }

    [ObservableProperty]
    public partial ImageSource Image { get; set; }

    public ObservableCollection<HotkeyInfo> Hotkeys { get; }
    public bool HasHotkeys => Hotkeys.Count > 0;

    public bool PluginState
    {
        get => !PluginMetadata.Disabled;
        set
        {
            if (PluginMetadata.Disabled == !value)
                return;

            PluginMetadata.Disabled = !value;
            _pluginSettingsObj.Disabled = !value;

            IReadOnlyList<HotkeyConflict> conflicts = _hotkeyManager.SetPluginHotkeysEnabled(PluginMetadata.ID, value);
            if (conflicts.Count > 0)
            {
                string summary = string.Join(
                    "\n",
                    conflicts.Select(static c => $"{c.HotkeyName} ({c.ConflictingHotkey.ToDisplayString()}) - {c.Reason}"));
                _notifications.Show(
                    "Hotkey Conflict",
                    $"Some hotkeys for {PluginMetadata.Name} were disabled due to conflicts:\n{summary}");
            }

            OnPropertyChanged();
        }
    }

    public int Priority
    {
        get => PluginMetadata.Priority;
        set
        {
            if (PluginMetadata.Priority == value)
                return;

            _pluginSettingsObj.Priority = value;
            _pluginManager.SetPluginPriority(PluginMetadata.ID, value);
            OnPropertyChanged();
        }
    }

    public string Version => "Version " + PluginMetadata.Version;
    public string ActionKeywordsText => string.Join(' ', PluginMetadata.ActionKeywords);
    public bool HasSpecificActionKeywords => PluginMetadata.ActionKeywords.Count > 0;
    public bool IsGlobalQueryEnabled => PluginMetadata.GlobalQueryEnabled;
    public bool HasActionKeywords => PluginMetadata.GlobalQueryEnabled || PluginMetadata.ActionKeywords.Count > 0;

    public PluginViewModel(
        Logger<PluginViewModel> logger,
        IImageLoader imageLoader,
        HotkeyManager hotkeyManager,
        INotificationAPI notifications,
        PluginManager pluginManager,
        PluginMetadata plugin,
        PluginSettingsObj settingsObj)
    {
        _logger = logger;
        _imageLoader = imageLoader;
        _hotkeyManager = hotkeyManager;
        _notifications = notifications;
        _pluginManager = pluginManager;
        PluginMetadata = plugin;
        _pluginSettingsObj = settingsObj;
        Hotkeys = [.. _hotkeyManager.GetPluginHotkeys(plugin.ID)];
        _hotkeyManager.HotkeysChanged += OnHotkeysChanged;

        if (PluginMetadata.Icon is { } lazyIcon)
        {
            try
            {
                Image = lazyIcon.Value;
            }
            catch (Exception e)
            {
                _logger.LogError(e, $"Failed to load icon for plugin {PluginMetadata.Name}");
                Image = Icons.App;
            }
        }
        else
        {
            Image = Icons.App;
            if (!string.IsNullOrEmpty(PluginMetadata.IcoPath))
                _ = LoadIconAsync(PluginMetadata.IcoPath);
        }
    }

    private void OnHotkeysChanged()
    {
        if (_disposed)
            return;

        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
            dispatcher.InvokeAsync(RefreshHotkeys);
        else
            RefreshHotkeys();
    }

    private void RefreshHotkeys()
    {
        if (_disposed)
            return;

        IReadOnlyList<HotkeyInfo> latest = _hotkeyManager.GetPluginHotkeys(PluginMetadata.ID);
        if (Hotkeys.Count == latest.Count)
        {
            bool unchanged = true;
            for (int i = 0; i < latest.Count; i++)
            {
                if (!ReferenceEquals(Hotkeys[i], latest[i]))
                {
                    unchanged = false;
                    break;
                }
            }

            if (unchanged)
                return;
        }

        HashSet<HotkeyInfo> latestSet = new(latest, ReferenceEqualityComparer.Instance);
        for (int i = Hotkeys.Count - 1; i >= 0; i--)
        {
            if (!latestSet.Contains(Hotkeys[i]))
                Hotkeys.RemoveAt(i);
        }

        for (int i = 0; i < latest.Count; i++)
        {
            HotkeyInfo item = latest[i];
            int existingIndex = Hotkeys.IndexOf(item);
            if (existingIndex == -1)
                Hotkeys.Insert(i, item);
            else if (existingIndex != i)
                Hotkeys.Move(existingIndex, i);
        }

        OnPropertyChanged(nameof(HasHotkeys));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _hotkeyManager.HotkeysChanged -= OnHotkeysChanged;
    }

    private async Task LoadIconAsync(string icoPath)
    {
        try
        {
            Image = await _imageLoader.LoadAsync(icoPath);
        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Failed to load icon for plugin {PluginMetadata.Name}");
        }
    }

    public Control? TryCreateSettingPanel()
    {
        if (!PluginState || PluginMetadata.Plugin is not ISettingProvider settingProvider)
            return null;

        try
        {
            return settingProvider.CreateSettingPanel();
        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Failed to create settings panel for {PluginMetadata.Name}");
            return null;
        }
    }

    public void OnActionKeywordsTextChanged()
    {
        OnPropertyChanged(nameof(ActionKeywordsText));
        OnPropertyChanged(nameof(HasSpecificActionKeywords));
        OnPropertyChanged(nameof(IsGlobalQueryEnabled));
        OnPropertyChanged(nameof(HasActionKeywords));
    }

    [RelayCommand]
    private void SetActionKeywords()
    {
        Window? owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(static w => w.IsActive);
        ActionKeywords changeKeywordsWindow = new(
            this,
            _pluginManager,
            _pluginSettingsObj.DefaultActionKeywords,
            _pluginSettingsObj.DefaultGlobalQueryEnabled)
        {
            Owner = owner
        };
        changeKeywordsWindow.ShowDialog();
    }
}

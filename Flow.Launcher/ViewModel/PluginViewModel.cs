using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;
using Flow.Launcher.Windows;
using PluginSettingsObj = Flow.Launcher.Core.UserSettings.Plugin;

namespace Flow.Launcher.ViewModel;

public partial class PluginViewModel : ObservableObject
{
    private readonly Logger<PluginViewModel> _logger;
    private readonly IImageLoader _imageLoader;
    private readonly HotkeyManager _hotkeyManager;
    private readonly PluginSettingsObj _pluginSettingsObj;

    public PluginMetadata PluginMetadata { get; }

    [ObservableProperty]
    public partial ImageSource Image { get; set; }

    public IReadOnlyList<HotkeyInfo> Hotkeys { get; }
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
                IPublicAPI.Instance.ShowMsg(
                    "Hotkey Conflict",
                    $"Some hotkeys for {PluginMetadata.Name} were disabled due to conflicts:\n{summary}",
                    string.Empty,
                    false);
            }

            OnPropertyChanged();
        }
    }

    public bool PluginHomeState
    {
        get => !PluginMetadata.HomeDisabled;
        set
        {
            PluginMetadata.HomeDisabled = !value;
            _pluginSettingsObj.HomeDisabled = !value;
            OnPropertyChanged();
        }
    }

    public int Priority
    {
        get => PluginMetadata.Priority;
        set
        {
            PluginMetadata.Priority = value;
            _pluginSettingsObj.Priority = value;
            OnPropertyChanged();
        }
    }

    public string Version => "Version " + PluginMetadata.Version;
    public string ActionKeywordsText => string.Join(' ', PluginMetadata.ActionKeywords);
    public bool HasActionKeywords => PluginMetadata.ActionKeywords.Count > 0;

    public PluginViewModel(
        Logger<PluginViewModel> logger,
        IImageLoader imageLoader,
        HotkeyManager hotkeyManager,
        PluginMetadata plugin,
        PluginSettingsObj settingsObj)
    {
        _logger = logger;
        _imageLoader = imageLoader;
        _hotkeyManager = hotkeyManager;
        PluginMetadata = plugin;
        _pluginSettingsObj = settingsObj;
        Hotkeys = _hotkeyManager.GetPluginHotkeys(plugin.ID);

        Image = _imageLoader.GenericProgramIcon;
        _ = LoadIconAsync();
    }

    private async Task LoadIconAsync()
    {
        Image = await _imageLoader.LoadAsync(PluginMetadata.IcoPath);
    }

    public Control? TryCreateSettingPanel()
    {
        if (PluginMetadata.Plugin is not ISettingProvider settingProvider)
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
    }

    [RelayCommand]
    private void SetActionKeywords()
    {
        ActionKeywords changeKeywordsWindow = new(this);
        changeKeywordsWindow.ShowDialog();
    }
}

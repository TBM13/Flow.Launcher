using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PowerLauncher.Core.Hotkeys;
using PowerLauncher.Core.Plugin;
using PowerLauncher.Core.Settings;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.ViewModel;
using Microsoft.Extensions.Logging;

namespace PowerLauncher.Settings.Pages;

public sealed record HomeQueryPluginOption(string Id, string Name)
{
    public override string ToString() => Name;
}

public partial class SettingsPluginsViewModel(
    ILoggerFactory loggerFactory, ISettingsAPI settings, IImageLoader imageLoader,
    PluginManager pluginManager, HotkeyManager hotkeyManager) : BaseSettingsPageViewModel, IDisposable
{
    private IReadOnlyList<PluginViewModel>? _plugins;
    private IReadOnlyList<HomeQueryPluginOption>? _homeQueryPluginOptions;

    public override string Title => "Plugins";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingDetail))]
    public partial PluginViewModel? SelectedPlugin { get; set; }

    public bool IsShowingDetail => SelectedPlugin is not null;

    public IReadOnlyList<HomeQueryPluginOption> HomeQueryPluginOptions => _homeQueryPluginOptions ??=
    [
        new(string.Empty, "None"),
        .. pluginManager.GetAllLoadedPlugins()
            .Where(static p => p.GlobalQueryEnabled || p.ActionKeywords.Count > 0)
            .OrderBy(static p => p.Name)
            .Select(static p => new HomeQueryPluginOption(p.ID, p.Name))
    ];

    public string SelectedHomeQueryPluginId
    {
        get => HomeQueryPluginOptions.Any(o => o.Id == settings.HomeQueryPluginID)
            ? settings.HomeQueryPluginID
            : string.Empty;
        set
        {
            if (settings.HomeQueryPluginID == value)
                return;

            settings.HomeQueryPluginID = value;
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<PluginViewModel> Plugins => _plugins ??=
    [
        .. pluginManager.GetAllLoadedPlugins()
            .OrderBy(static p => p.Name)
            .Select(plugin => new PluginViewModel(
                new(loggerFactory),
                imageLoader,
                hotkeyManager,
                pluginManager,
                plugin,
                settings.PluginSettings.GetPluginSettings(plugin.ID)
                    ?? throw new InvalidOperationException($"Settings not found for plugin '{plugin.ID}'")))
    ];

    public override void OnNavigatedTo()
    {
        SelectedPlugin = null;
    }

    [RelayCommand]
    private void OpenPlugin(PluginViewModel? plugin)
    {
        if (plugin is not null)
            SelectedPlugin = plugin;
    }

    [RelayCommand]
    private void BackToPlugins()
    {
        SelectedPlugin = null;
    }

    public void Dispose()
    {
        if (_plugins is null)
            return;

        foreach (PluginViewModel plugin in _plugins)
            plugin.Dispose();
    }
}

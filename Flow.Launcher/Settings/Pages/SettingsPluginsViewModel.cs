using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.ViewModel;
using Microsoft.Extensions.Logging;

namespace Flow.Launcher.Settings.Pages;

public sealed record HomeQueryPluginOption(string Id, string Name)
{
    public override string ToString() => Name;
}

public partial class SettingsPluginsViewModel(
    ILoggerFactory loggerFactory, ISettingsAPI settings, IImageLoader imageLoader,
    PluginManager pluginManager, HotkeyManager hotkeyManager, INotificationAPI notifications) : BaseSettingsPageViewModel, IDisposable
{
    private IReadOnlyList<PluginViewModel>? _plugins;
    private IReadOnlyList<HomeQueryPluginOption>? _homeQueryPluginOptions;

    public override string Title => "Plugins";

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
                notifications,
                pluginManager,
                plugin,
                settings.PluginSettings.GetPluginSettings(plugin.ID)
                    ?? throw new InvalidOperationException($"Settings not found for plugin '{plugin.ID}'")))
    ];

    public void Dispose()
    {
        if (_plugins is null)
            return;

        foreach (PluginViewModel plugin in _plugins)
            plugin.Dispose();
    }
}

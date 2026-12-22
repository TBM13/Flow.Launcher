using System.Collections.ObjectModel;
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
    private ObservableCollection<PluginViewModel>? _plugins;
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

    public ObservableCollection<PluginViewModel> Plugins => _plugins ??=
    [
        .. pluginManager.GetOrderedPlugins()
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

    public void MovePlugin(int oldIndex, int newIndex)
    {
        ObservableCollection<PluginViewModel> plugins = Plugins;
        if (oldIndex == newIndex
            || oldIndex < 0 || oldIndex >= plugins.Count
            || newIndex < 0 || newIndex >= plugins.Count)
        {
            return;
        }

        plugins.Move(oldIndex, newIndex);
        pluginManager.SetPluginOrder([.. plugins.Select(static p => p.PluginMetadata.ID)]);
    }

    public void Dispose()
    {
        if (_plugins is null)
            return;

        foreach (PluginViewModel plugin in _plugins)
            plugin.Dispose();
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.Settings.Pages;

namespace Flow.Launcher.Settings;

public partial class SettingViewModel : ObservableObject
{
    private readonly ILauncherAPI _launcher;

    public ISettingsAPI Settings { get; }

    [ObservableProperty]
    public partial BaseSettingsPageViewModel CurrentPage { get; set; }

    public IReadOnlyList<BaseSettingsPageViewModel> Pages { get; }

    public SettingViewModel(
        ISettingsAPI settings,
        ILauncherAPI launcher,
        SettingsGeneralViewModel generalVm,
        SettingsPluginsViewModel pluginVm,
        SettingsThemeViewModel themeVm,
        SettingsHotkeyViewModel hotkeyVm,
        SettingsAboutViewModel aboutVm)
    {
        Settings = settings;
        _launcher = launcher;
        Pages = [generalVm, pluginVm, themeVm, hotkeyVm, aboutVm];
        CurrentPage = generalVm;
    }

    partial void OnCurrentPageChanged(BaseSettingsPageViewModel value) => value.OnNavigatedTo();

    public void SaveAllSettings() => _ = Task.Run(_launcher.SaveAllSettings);
}

using Flow.Launcher.Core.Settings;
using Flow.Launcher.PluginSDK.UI;

namespace Flow.Launcher.Settings.Pages;

public class SettingsThemeViewModel(ISettingsAPI settings) : BaseSettingsPageViewModel
{
    public ISettingsAPI Settings { get; } = settings;

    public override string Title => "Appearance";
    public override string IconPath => "pack://application:,,,/Images/theme.png";

    public static IReadOnlyList<int> MaxResultsRange { get; } =
        [.. Enumerable.Range(Const.MinResultsToShow, Const.MaxResultsToShow - Const.MinResultsToShow + 1)];

    public IReadOnlyList<LocalizedEnumItem<ColorScheme>> ColorSchemeItems => EnumLocalization<ColorScheme>.Items;
}

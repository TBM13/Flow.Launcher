using Flow.Launcher.Core.Settings;
using Flow.Launcher.PluginSDK.UI;

namespace Flow.Launcher.Settings.Pages;

public class SettingsGeneralViewModel(ISettingsAPI settings) : BaseSettingsPageViewModel
{
    public override string Title => "General";

    public ISettingsAPI Settings { get; } = settings;

    public IReadOnlyList<LocalizedEnumItem<LastQueryMode>> LastQueryModeItems => EnumLocalization<LastQueryMode>.Items;
}

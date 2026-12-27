using PowerLauncher.Core.Settings;
using PowerLauncher.PluginSDK.UI;

namespace PowerLauncher.Settings.Pages;

public class SettingsGeneralViewModel(ISettingsAPI settings) : BaseSettingsPageViewModel
{
    public override string Title => "General";

    public ISettingsAPI Settings { get; } = settings;

    public IReadOnlyList<LocalizedEnumItem<LastQueryMode>> LastQueryModeItems => EnumLocalization<LastQueryMode>.Items;
}

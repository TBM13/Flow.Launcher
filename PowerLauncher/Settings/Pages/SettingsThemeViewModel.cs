using PowerLauncher.Core.Hotkeys;
using PowerLauncher.Core.Settings;
using PowerLauncher.Interop.Hardware;
using PowerLauncher.PluginSDK.Hotkeys;
using PowerLauncher.PluginSDK.Logging;
using PowerLauncher.PluginSDK.UI;

namespace PowerLauncher.Settings.Pages;

public class SettingsThemeViewModel(
    Logger<SettingsThemeViewModel> logger,
    ISettingsAPI settings,
    HotkeyManager hotkeyManager) : BaseSettingsPageViewModel
{
    public ISettingsAPI Settings { get; } = settings;

    public override string Title => "Appearance";

    public static IReadOnlyList<int> MaxResultsRange { get; } =
        [.. Enumerable.Range(Const.MinResultsToShow, Const.MaxResultsToShow - Const.MinResultsToShow + 1)];

    public IReadOnlyList<LocalizedEnumItem<ColorScheme>> ColorSchemeItems => EnumLocalization<ColorScheme>.Items;

    public List<int> ScreenNumbers
    {
        get
        {
            try
            {
                return [.. MonitorHelper.GetDisplayMonitors().Select(static (_, index) => index + 1)];
            }
            catch (Exception ex)
            {
                logger.LogError(ex, $"Failed to get screen numbers");
                return [];
            }
        }
    }

    public IReadOnlyList<LocalizedEnumItem<DisplayType>> DisplayItems => EnumLocalization<DisplayType>.Items;

    public IReadOnlyList<LocalizedEnumItem<DisplayPosition>> DisplayPositionItems => EnumLocalization<DisplayPosition>.Items;

    public string AlwaysPreviewDescription
    {
        get
        {
            Hotkey togglePreview = hotkeyManager.GetHotkeyInformation(DefaultHotkeys.TogglePreviewId).Hotkey;
            return togglePreview.IsValid
                ? $"Open the preview panel automatically. Press {togglePreview.ToDisplayString()} to toggle it."
                : "Open the preview panel automatically.";
        }
    }
}

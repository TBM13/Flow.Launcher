using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.Settings.Pages;

public sealed record HotkeySettingItem(HotkeyInfo HotkeyInfo, string IconGlyph);

public partial class SettingsHotkeyViewModel : BaseSettingsPageViewModel
{
    public override string Title => "Hotkeys";
    public override string IconPath => "pack://application:,,,/Images/keyboard.png";

    public IReadOnlyList<HotkeySettingItem> GlobalHotkeys { get; }
    public IReadOnlyList<HotkeySettingItem> AppHotkeys { get; }

    public SettingsHotkeyViewModel(HotkeyManager hotkeyManager)
    {
        GlobalHotkeys = [.. hotkeyManager.GetCoreGlobalHotkeys().Select(CreateItem)];
        AppHotkeys = [.. hotkeyManager.GetCoreAppHotkeys().Select(CreateItem)];
    }

    private static HotkeySettingItem CreateItem(HotkeyInfo info) => new(info, GetIconGlyph(info.Id));

    private static string GetIconGlyph(string hotkeyId) => hotkeyId switch
    {
        DefaultHotkeys.ToggleFlowLauncherId => "\xeda7",
        DefaultHotkeys.MagicQueryId => "\xe945",
        DefaultHotkeys.OpenResultId => "\xe751",
        DefaultHotkeys.EscapeId => "\xe711",
        DefaultHotkeys.TogglePreviewId => "\xe8a1",
        DefaultHotkeys.AutocompleteId => "\xe893",
        DefaultHotkeys.SelectNextResultId => "\xe74b",
        DefaultHotkeys.SelectPreviousResultId => "\xe74a",
        DefaultHotkeys.SelectNextPageId => "\xf0ae",
        DefaultHotkeys.SelectPreviousPageId => "\xf0ad",
        DefaultHotkeys.SelectFirstResultId => "\xe74a",
        DefaultHotkeys.SelectLastResultId => "\xe74b",
        DefaultHotkeys.ShowContextMenuId => "\xede3",
        DefaultHotkeys.HideContextMenuId => "\xede3",
        DefaultHotkeys.RequeryId => "\xe72c",
        DefaultHotkeys.CopyAlternativeId => "\xe8c8",
        DefaultHotkeys.IncreaseWindowWidthId => "\xe7ea",
        DefaultHotkeys.DecreaseWindowWidthId => "\xe7ea",
        DefaultHotkeys.IncreaseMaxResultsId => "\xe7eb",
        DefaultHotkeys.DecreaseMaxResultsId => "\xe7eb",
        _ => "\xe765"
    };
}

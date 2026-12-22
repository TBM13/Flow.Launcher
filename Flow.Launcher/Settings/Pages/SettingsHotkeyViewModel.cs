using System.Windows.Input;
using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.Settings.Pages;

public sealed record HotkeyControlItem
{
    public HotkeyInfo? HotkeyInfo { get; }
    public Hotkey? StaticHotkey { get; }
    public string? Label { get; }
    public string ToolTipText { get; }

    public HotkeyControlItem(HotkeyInfo hotkeyInfo, string? label = null)
    {
        HotkeyInfo = hotkeyInfo;
        Label = label;
        ToolTipText = string.IsNullOrWhiteSpace(hotkeyInfo.Description)
            ? hotkeyInfo.Name
            : $"{hotkeyInfo.Name}\n\n{hotkeyInfo.Description}";
    }

    public HotkeyControlItem(Hotkey staticHotkey, string toolTipText, string? label = null)
    {
        StaticHotkey = staticHotkey;
        Label = label;
        ToolTipText = toolTipText;
    }
}

public sealed record HotkeySettingItem(
    string Header,
    string? Description,
    string IconGlyph,
    HotkeyControlItem Primary,
    HotkeyControlItem? Secondary = null)
{
    public bool IsPaired => Secondary is not null;
}

public class SettingsHotkeyViewModel : BaseSettingsPageViewModel
{
    private sealed record HotkeyGroupSpec(
        string PrimaryId,
        string PrimaryLabel,
        string SecondaryId,
        string SecondaryLabel,
        string Header,
        string Description,
        string IconGlyph);

    private static readonly HotkeyGroupSpec[] AppHotkeyGroups =
    [
        new(
            DefaultHotkeys.SelectPreviousResultId, "Previous",
            DefaultHotkeys.SelectNextResultId, "Next",
            "Navigate results",
            "Move selection up or down in the results list.",
            "\xe8cb"),
        new(
            DefaultHotkeys.SelectPreviousPageId, "Previous",
            DefaultHotkeys.SelectNextPageId, "Next",
            "Navigate pages",
            "Jump one page up or down in the results list.",
            "\xe8cb"),
        new(
            DefaultHotkeys.SelectFirstResultId, "First",
            DefaultHotkeys.SelectLastResultId, "Last",
            "Jump to edge",
            "Select the first or last result.",
            "\xe8cb"),
        new(
            DefaultHotkeys.HideContextMenuId, "Close",
            DefaultHotkeys.ShowContextMenuId, "Open",
            "Result context menu",
            "Close or open the context menu for the selected result.",
            "\xede3"),
        new(
            DefaultHotkeys.DecreaseWindowWidthId, "Decrease",
            DefaultHotkeys.IncreaseWindowWidthId, "Increase",
            "Window width",
            "Adjust the width of the search window.",
            "\xe740"),
        new(
            DefaultHotkeys.DecreaseMaxResultsId, "Decrease",
            DefaultHotkeys.IncreaseMaxResultsId, "Increase",
            "Window height",
            "Adjust the maximum number of visible results.",
            "\xe740"),
    ];

    public override string Title => "Hotkeys";

    public ISettingsAPI Settings { get; }

    public IReadOnlyList<HotkeySettingItem> GlobalHotkeys { get; }
    public IReadOnlyList<HotkeySettingItem> AppHotkeys { get; }

    public SettingsHotkeyViewModel(HotkeyManager hotkeyManager, ISettingsAPI settings)
    {
        Settings = settings;
        GlobalHotkeys = [.. hotkeyManager.GetCoreGlobalHotkeys().Select(CreateSingleItem)];
        AppHotkeys = BuildGroupedItems(hotkeyManager.GetCoreAppHotkeys(), AppHotkeyGroups);
    }

    private static IReadOnlyList<HotkeySettingItem> BuildGroupedItems(
        IReadOnlyList<AppHotkeyInfo> hotkeys,
        HotkeyGroupSpec[] groups)
    {
        Dictionary<string, AppHotkeyInfo> byId = new(hotkeys.Count, StringComparer.Ordinal);
        foreach (AppHotkeyInfo info in hotkeys)
            byId[info.Id] = info;

        Dictionary<string, HotkeyGroupSpec> groupByMemberId = new(groups.Length * 2, StringComparer.Ordinal);
        foreach (HotkeyGroupSpec group in groups)
        {
            if (byId.ContainsKey(group.PrimaryId) && byId.ContainsKey(group.SecondaryId))
            {
                groupByMemberId[group.PrimaryId] = group;
                groupByMemberId[group.SecondaryId] = group;
            }
        }

        List<HotkeySettingItem> items = new(hotkeys.Count);
        HashSet<string> consumed = new(StringComparer.Ordinal);

        foreach (AppHotkeyInfo info in hotkeys)
        {
            if (!consumed.Add(info.Id))
                continue;

            if (info.Id == DefaultHotkeys.CopyAlternativeId)
            {
                items.Add(new HotkeySettingItem(
                    "Copy result",
                    "Copy the selected result (files/folders directly) or its text/path as plain text.",
                    GetIconGlyph(info.Id),
                    new HotkeyControlItem(
                        new Hotkey(Key.C, ModifierKeys.Control),
                        "Copy selected result\n\nCopies a file/folder or text of the selected result. Cannot be edited.",
                        "File / Text"),
                    new HotkeyControlItem(info, "Plain text")));
            }
            else if (groupByMemberId.TryGetValue(info.Id, out HotkeyGroupSpec? group))
            {
                AppHotkeyInfo primary = byId[group.PrimaryId];
                AppHotkeyInfo secondary = byId[group.SecondaryId];
                consumed.Add(group.PrimaryId);
                consumed.Add(group.SecondaryId);

                items.Add(new HotkeySettingItem(
                    group.Header,
                    group.Description,
                    group.IconGlyph,
                    new HotkeyControlItem(primary, group.PrimaryLabel),
                    new HotkeyControlItem(secondary, group.SecondaryLabel)));
            }
            else
            {
                items.Add(CreateSingleItem(info));
            }
        }

        return items;
    }

    private static HotkeySettingItem CreateSingleItem(HotkeyInfo info) => new(
        info.Name,
        info.Description,
        GetIconGlyph(info.Id),
        new HotkeyControlItem(info));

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

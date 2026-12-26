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
    public bool HasLeadingSeparator { get; init; }

    public HotkeyControlItem(HotkeyInfo hotkeyInfo, string? label = null, bool hasLeadingSeparator = false)
    {
        HotkeyInfo = hotkeyInfo;
        Label = label;
        HasLeadingSeparator = hasLeadingSeparator;
        ToolTipText = string.IsNullOrWhiteSpace(hotkeyInfo.Description)
            ? hotkeyInfo.Name
            : $"{hotkeyInfo.Name}\n\n{hotkeyInfo.Description}";
    }

    public HotkeyControlItem(Hotkey staticHotkey, string toolTipText, string? label = null, bool hasLeadingSeparator = false)
    {
        StaticHotkey = staticHotkey;
        Label = label;
        HasLeadingSeparator = hasLeadingSeparator;
        ToolTipText = toolTipText;
    }
}

public sealed record HotkeySettingItem(
    string Header,
    string? Description,
    string IconGlyph,
    IReadOnlyList<HotkeyControlItem> Controls)
{
    public HotkeyControlItem Primary => Controls[0];
    public bool IsGrouped => Controls.Count > 1;
}

public class SettingsHotkeyViewModel : BaseSettingsPageViewModel
{
    private sealed record HotkeyGroupMember(string Id, string Label);

    private sealed record HotkeyGroupSpec(
        HotkeyGroupMember[] Members,
        string Header,
        string Description,
        string IconGlyph);

    private static readonly HotkeyGroupSpec[] AppHotkeyGroups =
    [
        new(
            [
                new(DefaultHotkeys.SelectPreviousResultId, "Previous"),
                new(DefaultHotkeys.SelectNextResultId, "Next")
            ],
            "Navigate results",
            "Move selection up or down in the results list.",
            "\xe8cb"),
        new(
            [
                new(DefaultHotkeys.SelectPreviousPageId, "Previous"),
                new(DefaultHotkeys.SelectNextPageId, "Next")
            ],
            "Navigate pages",
            "Jump one page up or down in the results list.",
            "\xe8cb"),
        new(
            [
                new(DefaultHotkeys.SelectFirstResultId, "First"),
                new(DefaultHotkeys.SelectLastResultId, "Last")
            ],
            "Jump to edge",
            "Select the first or last result.",
            "\xe8cb"),
        new(
            [
                new(DefaultHotkeys.HideContextMenuId, "Close"),
                new(DefaultHotkeys.ShowContextMenuId, "Open"),
                new(DefaultHotkeys.ShowExtendedContextMenuId, "Extended")
            ],
            "Result context menu",
            "Close, open, or open the extended context menu for the selected result.",
            "\xede3"),
        new(
            [
                new(DefaultHotkeys.DecreaseWindowWidthId, "Decrease"),
                new(DefaultHotkeys.IncreaseWindowWidthId, "Increase")
            ],
            "Window width",
            "Adjust the width of the search window.",
            "\xe740"),
        new(
            [
                new(DefaultHotkeys.DecreaseMaxResultsId, "Decrease"),
                new(DefaultHotkeys.IncreaseMaxResultsId, "Increase")
            ],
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

        Dictionary<string, HotkeyGroupSpec> groupByMemberId = new(StringComparer.Ordinal);
        foreach (HotkeyGroupSpec group in groups)
        {
            if (group.Members.All(m => byId.ContainsKey(m.Id)))
            {
                foreach (HotkeyGroupMember member in group.Members)
                    groupByMemberId[member.Id] = group;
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
                    [
                        new HotkeyControlItem(
                            new Hotkey(Key.C, ModifierKeys.Control),
                            "Copy selected result\n\nCopies a file/folder or text of the selected result. Cannot be edited.",
                            "File / Text"),
                        new HotkeyControlItem(info, "Plain text", hasLeadingSeparator: true)
                    ]));
            }
            else if (groupByMemberId.TryGetValue(info.Id, out HotkeyGroupSpec? group))
            {
                HotkeyControlItem[] controls = new HotkeyControlItem[group.Members.Length];
                for (int i = 0; i < group.Members.Length; i++)
                {
                    HotkeyGroupMember member = group.Members[i];
                    consumed.Add(member.Id);
                    controls[i] = new HotkeyControlItem(byId[member.Id], member.Label, hasLeadingSeparator: i > 0);
                }

                items.Add(new HotkeySettingItem(
                    group.Header,
                    group.Description,
                    group.IconGlyph,
                    controls));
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
        [new HotkeyControlItem(info)]);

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
        DefaultHotkeys.ShowExtendedContextMenuId => "\xede3",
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

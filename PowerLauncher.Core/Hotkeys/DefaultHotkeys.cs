using System.Windows.Input;
using CommunityToolkit.Mvvm.DependencyInjection;
using PowerLauncher.Core.Plugin;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.Hotkeys;

namespace PowerLauncher.Core.Hotkeys;

public static class DefaultHotkeys
{
    // Global hotkey IDs
    public const string TogglePowerLauncherId = "TogglePowerLauncher";
    public const string MagicQueryId = "MagicQuery";

    // App hotkey IDs
    public const string OpenResultId = CoreHotkeyIds.OpenResultId;
    public const string EscapeId = CoreHotkeyIds.EscapeId;
    public const string TogglePreviewId = CoreHotkeyIds.TogglePreviewId;
    public const string AutocompleteId = CoreHotkeyIds.AutocompleteId;
    public const string SelectNextResultId = CoreHotkeyIds.SelectNextResultId;
    public const string SelectPreviousResultId = CoreHotkeyIds.SelectPreviousResultId;
    public const string SelectNextPageId = CoreHotkeyIds.SelectNextPageId;
    public const string SelectPreviousPageId = CoreHotkeyIds.SelectPreviousPageId;
    public const string SelectFirstResultId = CoreHotkeyIds.SelectFirstResultId;
    public const string SelectLastResultId = CoreHotkeyIds.SelectLastResultId;
    public const string ShowContextMenuId = CoreHotkeyIds.ShowContextMenuId;
    public const string ShowExtendedContextMenuId = CoreHotkeyIds.ShowExtendedContextMenuId;
    public const string HideContextMenuId = CoreHotkeyIds.HideContextMenuId;
    public const string RequeryId = CoreHotkeyIds.RequeryId;
    public const string CopyAlternativeId = CoreHotkeyIds.CopyAlternativeId;
    public const string IncreaseWindowWidthId = "IncreaseWindowWidth";
    public const string DecreaseWindowWidthId = "DecreaseWindowWidth";
    public const string IncreaseMaxResultsId = "IncreaseMaxResults";
    public const string DecreaseMaxResultsId = "DecreaseMaxResults";

    public static GlobalHotkeyInfo[] CreateGlobalHotkeys() =>
    [
        new()
        {
            Id = TogglePowerLauncherId,
            Name = "Toggle PowerLauncher",
            Description = "Show or hide the launcher window.",
            DefaultHotkey = new(modifiers: ModifierKeys.Windows),
            CanBeDisabled = false,
            OnHotkeyTriggered = () =>
            {
                ILauncherAPI launcher = Ioc.Default.GetRequiredService<ILauncherAPI>();
                if (launcher.IsLauncherWindowVisible)
                    launcher.HideLauncherWindow();
                else
                    launcher.ShowLauncherWindow();
            }
        },
        new()
        {
            Id = MagicQueryId,
            Name = "Magic Query",
            Description = "Show the launcher window with a context-aware query (e.g. the active File Explorer folder).",
            DefaultHotkey = new(modifiers: ModifierKeys.Windows | ModifierKeys.Shift),
            OnHotkeyTriggered = () =>
            {
                // Generate magic query before showing the launcher window since
                // some plugins may need to know which window is focused right now
                string? query = Ioc.Default.GetRequiredService<PluginManager>().GenerateMagicQuery();
                ILauncherAPI launcher = Ioc.Default.GetRequiredService<ILauncherAPI>();

                if (!launcher.IsLauncherWindowVisible)
                    launcher.ShowLauncherWindow();

                if (query is not null)
                    launcher.ChangeQuery(query);
            }
        }
    ];

    public static AppHotkeyInfo[] CreateAppHotkeys() =>
    [
        new()
        {
            Id = OpenResultId,
            Name = "Confirm / Open",
            Description = "Execute the selected result or confirm the focused item.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.Confirm),
            NavigationAction = NavigationAction.Confirm,
            DefaultHotkey = default
        },
        new()
        {
            Id = EscapeId,
            Name = "Cancel",
            Description = "Close the current menu, dropdown, preview, or hide PowerLauncher.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.Cancel),
            NavigationAction = NavigationAction.Cancel,
            DefaultHotkey = default
        },
        new()
        {
            Id = SelectNextResultId,
            Name = "Next item",
            Description = "Move selection down in results, menus, dropdowns, and lists.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.SelectNext),
            NavigationAction = NavigationAction.SelectNext,
            DefaultHotkey = default
        },
        new()
        {
            Id = SelectPreviousResultId,
            Name = "Previous item",
            Description = "Move selection up in results, menus, dropdowns, and lists.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.SelectPrevious),
            NavigationAction = NavigationAction.SelectPrevious,
            DefaultHotkey = default
        },
        new()
        {
            Id = SelectNextPageId,
            Name = "Next page",
            Description = "Jump one page down in results, menus, dropdowns, and lists.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.SelectNextPage),
            NavigationAction = NavigationAction.SelectNextPage,
            DefaultHotkey = default
        },
        new()
        {
            Id = SelectPreviousPageId,
            Name = "Previous page",
            Description = "Jump one page up in results, menus, dropdowns, and lists.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.SelectPreviousPage),
            NavigationAction = NavigationAction.SelectPreviousPage,
            DefaultHotkey = default
        },
        new()
        {
            Id = SelectFirstResultId,
            Name = "First item",
            Description = "Jump to the first item in results, menus, dropdowns, and lists.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.SelectFirst),
            NavigationAction = NavigationAction.SelectFirst,
            DefaultHotkey = default
        },
        new()
        {
            Id = SelectLastResultId,
            Name = "Last item",
            Description = "Jump to the last item in results, menus, dropdowns, and lists.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.SelectLast),
            NavigationAction = NavigationAction.SelectLast,
            DefaultHotkey = default
        },
        new()
        {
            Id = ShowContextMenuId,
            Name = "Open menu / Expand",
            Description = "Open the context menu for the selected item or expand a submenu.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.OpenContextMenu),
            NavigationAction = NavigationAction.OpenContextMenu,
            DefaultHotkey = default
        },
        new()
        {
            Id = ShowExtendedContextMenuId,
            Name = "Open extended menu",
            Description = "Open the extended context menu for the selected result.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.OpenExtendedContextMenu),
            NavigationAction = NavigationAction.OpenExtendedContextMenu,
            DefaultHotkey = default
        },
        new()
        {
            Id = HideContextMenuId,
            Name = "Close menu / Collapse",
            Description = "Close the current submenu, context menu, or dropdown.",
            FixedHotkey = NavigationHotkeys.GetPrimaryHotkey(NavigationAction.CloseContextMenu),
            NavigationAction = NavigationAction.CloseContextMenu,
            DefaultHotkey = default
        },
        new()
        {
            Id = TogglePreviewId,
            Name = "Toggle preview pane",
            Description = "Show or hide the preview panel.",
            DefaultHotkey = new(mainKey: Key.F1)
        },
        new()
        {
            Id = AutocompleteId,
            Name = "Autocomplete",
            Description = "Fill the query box with the selected result's autocomplete text.",
            DefaultHotkey = new(mainKey: Key.Tab)
        },
        new()
        {
            Id = RequeryId,
            Name = "Refresh search results",
            DefaultHotkey = new(mainKey: Key.R, modifiers: ModifierKeys.Control)
        },
        new()
        {
            Id = CopyAlternativeId,
            Name = "Copy result text",
            Description = "Copies the text of the selected result as plain text.",
            DefaultHotkey = new(mainKey: Key.C, modifiers: ModifierKeys.Control | ModifierKeys.Shift)
        },
        new()
        {
            Id = IncreaseWindowWidthId,
            Name = "Increase window width",
            DefaultHotkey = new(mainKey: Key.OemCloseBrackets, modifiers: ModifierKeys.Control)
        },
        new()
        {
            Id = DecreaseWindowWidthId,
            Name = "Decrease window width",
            DefaultHotkey = new(mainKey: Key.OemOpenBrackets, modifiers: ModifierKeys.Control)
        },
        new()
        {
            Id = IncreaseMaxResultsId,
            Name = "Increase visible results",
            DefaultHotkey = new(mainKey: Key.OemPlus, modifiers: ModifierKeys.Control)
        },
        new()
        {
            Id = DecreaseMaxResultsId,
            Name = "Decrease visible results",
            DefaultHotkey = new(mainKey: Key.OemMinus, modifiers: ModifierKeys.Control)
        }
    ];
}

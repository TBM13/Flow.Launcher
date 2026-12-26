using System.Windows.Input;
using CommunityToolkit.Mvvm.DependencyInjection;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.Core.Hotkeys;

public static class DefaultHotkeys
{
    // Global hotkey IDs
    public const string ToggleFlowLauncherId = "ToggleFlowLauncher";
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
            Id = ToggleFlowLauncherId,
            Name = "Toggle Flow Launcher",
            Description = "Show or hide the search window.",
            DefaultHotkey = new(modifiers: ModifierKeys.Windows),
            CanBeDisabled = false,
            OnHotkeyTriggered = () =>
            {
                ILauncherAPI launcher = Ioc.Default.GetRequiredService<ILauncherAPI>();
                if (launcher.IsMainWindowVisible)
                    launcher.HideMainWindow();
                else
                    launcher.ShowMainWindow();
            }
        },
        new()
        {
            Id = MagicQueryId,
            Name = "Magic Query",
            Description = "Show the search window with a context-aware query (e.g. the active File Explorer folder).",
            DefaultHotkey = new(modifiers: ModifierKeys.Windows | ModifierKeys.Shift),
            OnHotkeyTriggered = () =>
            {
                // Generate magic query before showing the main window since
                // some plugins may need to know which window is focused right now
                string? query = Ioc.Default.GetRequiredService<PluginManager>().GenerateMagicQuery();
                ILauncherAPI launcher = Ioc.Default.GetRequiredService<ILauncherAPI>();

                if (!launcher.IsMainWindowVisible)
                    launcher.ShowMainWindow();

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
            Name = "Open selected result",
            Description = "Execute the currently selected result.",
            DefaultHotkey = new(mainKey: Key.Return),
            CanBeDisabled = false
        },
        new()
        {
            Id = EscapeId,
            Name = "Close / Back",
            Description = "Exit the context menu of a result or hide Flow Launcher.",
            DefaultHotkey = new(mainKey: Key.Escape),
            CanBeDisabled = false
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
            Id = SelectNextResultId,
            Name = "Next result",
            DefaultHotkey = new(mainKey: Key.Down)
        },
        new()
        {
            Id = SelectPreviousResultId,
            Name = "Previous result",
            DefaultHotkey = new(mainKey: Key.Up)
        },
        new()
        {
            Id = SelectNextPageId,
            Name = "Next page",
            DefaultHotkey = new(mainKey: Key.PageDown)
        },
        new()
        {
            Id = SelectPreviousPageId,
            Name = "Previous page",
            DefaultHotkey = new(mainKey: Key.PageUp)
        },
        new()
        {
            Id = SelectFirstResultId,
            Name = "First result",
            DefaultHotkey = new(mainKey: Key.Home)
        },
        new()
        {
            Id = SelectLastResultId,
            Name = "Last result",
            DefaultHotkey = new(mainKey: Key.End)
        },
        new()
        {
            Id = ShowContextMenuId,
            Name = "Show result context menu",
            DefaultHotkey = new(mainKey: Key.Right)
        },
        new()
        {
            Id = ShowExtendedContextMenuId,
            Name = "Show extended context menu",
            Description = "Opens the extended context menu for the selected result.",
            DefaultHotkey = new(mainKey: Key.Right, modifiers: ModifierKeys.Shift)
        },
        new()
        {
            Id = HideContextMenuId,
            Name = "Hide result context menu",
            DefaultHotkey = new(mainKey: Key.Left)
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

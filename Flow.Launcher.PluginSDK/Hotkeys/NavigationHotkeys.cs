using System.Windows.Input;

namespace Flow.Launcher.PluginSDK.Hotkeys;

/// <summary>
/// Built-in navigation actions that have a fixed primary key and an optional user-configured extra hotkey.
/// </summary>
public enum NavigationAction
{
    Confirm,
    Cancel,
    SelectNext,
    SelectPrevious,
    SelectNextPage,
    SelectPreviousPage,
    SelectFirst,
    SelectLast,
    OpenContextMenu,
    OpenExtendedContextMenu,
    CloseContextMenu
}

/// <summary>
/// Resolves a pressed <see cref="Hotkey"/> into a <see cref="NavigationAction"/>, indicating whether
/// it matched the built-in primary key or a user-configured extra hotkey.
/// </summary>
public delegate bool NavigationHotkeyResolver(Hotkey pressed, out NavigationAction action, out bool isFixed);

/// <summary>
/// Defines the built-in primary keys and hotkey IDs for <see cref="NavigationAction"/>s.
/// </summary>
public static class NavigationHotkeys
{
    public static ReadOnlySpan<NavigationAction> AllActions =>
    [
        NavigationAction.Confirm,
        NavigationAction.Cancel,
        NavigationAction.SelectNext,
        NavigationAction.SelectPrevious,
        NavigationAction.SelectNextPage,
        NavigationAction.SelectPreviousPage,
        NavigationAction.SelectFirst,
        NavigationAction.SelectLast,
        NavigationAction.OpenContextMenu,
        NavigationAction.OpenExtendedContextMenu,
        NavigationAction.CloseContextMenu
    ];

    public static Hotkey GetPrimaryHotkey(NavigationAction action) => action switch
    {
        NavigationAction.Confirm => new(Key.Return),
        NavigationAction.Cancel => new(Key.Escape),
        NavigationAction.SelectNext => new(Key.Down),
        NavigationAction.SelectPrevious => new(Key.Up),
        NavigationAction.SelectNextPage => new(Key.PageDown),
        NavigationAction.SelectPreviousPage => new(Key.PageUp),
        NavigationAction.SelectFirst => new(Key.Home),
        NavigationAction.SelectLast => new(Key.End),
        NavigationAction.OpenContextMenu => new(Key.Right),
        NavigationAction.OpenExtendedContextMenu => new(Key.Right, ModifierKeys.Shift),
        NavigationAction.CloseContextMenu => new(Key.Left),
        _ => default
    };

    public static string GetHotkeyId(NavigationAction action) => action switch
    {
        NavigationAction.Confirm => CoreHotkeyIds.OpenResultId,
        NavigationAction.Cancel => CoreHotkeyIds.EscapeId,
        NavigationAction.SelectNext => CoreHotkeyIds.SelectNextResultId,
        NavigationAction.SelectPrevious => CoreHotkeyIds.SelectPreviousResultId,
        NavigationAction.SelectNextPage => CoreHotkeyIds.SelectNextPageId,
        NavigationAction.SelectPreviousPage => CoreHotkeyIds.SelectPreviousPageId,
        NavigationAction.SelectFirst => CoreHotkeyIds.SelectFirstResultId,
        NavigationAction.SelectLast => CoreHotkeyIds.SelectLastResultId,
        NavigationAction.OpenContextMenu => CoreHotkeyIds.ShowContextMenuId,
        NavigationAction.OpenExtendedContextMenu => CoreHotkeyIds.ShowExtendedContextMenuId,
        NavigationAction.CloseContextMenu => CoreHotkeyIds.HideContextMenuId,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
    };

    public static bool TryMatchPrimary(Hotkey pressed, out NavigationAction action)
    {
        if (pressed.Modifiers == ModifierKeys.None)
        {
            switch (pressed.MainKey)
            {
                case Key.Return:
                    action = NavigationAction.Confirm;
                    return true;
                case Key.Escape:
                    action = NavigationAction.Cancel;
                    return true;
                case Key.Down:
                    action = NavigationAction.SelectNext;
                    return true;
                case Key.Up:
                    action = NavigationAction.SelectPrevious;
                    return true;
                case Key.PageDown:
                    action = NavigationAction.SelectNextPage;
                    return true;
                case Key.PageUp:
                    action = NavigationAction.SelectPreviousPage;
                    return true;
                case Key.Home:
                    action = NavigationAction.SelectFirst;
                    return true;
                case Key.End:
                    action = NavigationAction.SelectLast;
                    return true;
                case Key.Right:
                    action = NavigationAction.OpenContextMenu;
                    return true;
                case Key.Left:
                    action = NavigationAction.CloseContextMenu;
                    return true;
            }
        }
        else if (pressed.Modifiers == ModifierKeys.Shift && pressed.MainKey == Key.Right)
        {
            action = NavigationAction.OpenExtendedContextMenu;
            return true;
        }

        action = default;
        return false;
    }

    public static bool IsReservedPrimaryHotkey(Hotkey hotkey) => TryMatchPrimary(hotkey, out _);

    public static bool TryMatch(
        Hotkey pressed,
        Func<string, Hotkey>? getAlternateHotkey,
        out NavigationAction action,
        out bool isFixed)
    {
        if (TryMatchPrimary(pressed, out action))
        {
            isFixed = true;
            return true;
        }

        if (getAlternateHotkey is not null && pressed.IsValid && pressed.MainKey != Key.None)
        {
            foreach (NavigationAction candidate in AllActions)
            {
                Hotkey alternate = getAlternateHotkey(GetHotkeyId(candidate));
                if (alternate.IsValid && alternate == pressed)
                {
                    action = candidate;
                    isFixed = false;
                    return true;
                }
            }
        }

        action = default;
        isFixed = false;
        return false;
    }
}

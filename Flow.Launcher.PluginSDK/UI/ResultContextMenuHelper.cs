using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.PluginSDK.UI;

public static class ResultContextMenuHelper
{
    /// <summary>
    /// <see cref="CustomPopupPlacementCallback"/> that horizontally centers the context menu on its
    /// target container (accounting for the menu's measured width) and vertically aligns its top edge
    /// to the vertical midpoint of the target.
    /// </summary>
    public static CustomPopupPlacement[] CenterOnTargetPlacement(
        Size popupSize,
        Size targetSize,
        Point offset)
    {
        double x = (targetSize.Width - popupSize.Width) / 2;
        double y = targetSize.Height / 2;
        return [new CustomPopupPlacement(new Point(x, y), PopupPrimaryAxis.Horizontal)];
    }
    public static void PopulateItems(
        ItemCollection target,
        IReadOnlyList<ContextMenuItem> items,
        Action<ContextMenuItem> onInvoke,
        FontFamily? iconFontFamily = null)
    {
        target.Clear();

        bool pendingSeparator = false;
        bool hasAddedActionItem = false;

        foreach (ContextMenuItem item in items)
        {
            if (item.IsSeparator)
            {
                if (hasAddedActionItem)
                    pendingSeparator = true;
                continue;
            }

            if (pendingSeparator)
            {
                target.Add(new Separator());
                pendingSeparator = false;
            }

            target.Add(CreateMenuItem(item, onInvoke, iconFontFamily));
            hasAddedActionItem = true;
        }
    }

    private static MenuItem CreateMenuItem(
        ContextMenuItem item,
        Action<ContextMenuItem> onInvoke,
        FontFamily? iconFontFamily)
    {
        MenuItem menuItem = new()
        {
            Header = item.Header,
            IsEnabled = item.IsEnabled,
            Icon = CreateIcon(item, iconFontFamily)
        };

        if (!string.IsNullOrEmpty(item.ToolTip))
        {
            menuItem.ToolTip = item.ToolTip;
            // PlacementMode.Right positions to the right of the MenuItem and automatically flips to the left when clipped
            ToolTipService.SetPlacement(menuItem, PlacementMode.Right);
            ToolTipService.SetVerticalOffset(menuItem, -6);
        }

        if (!string.IsNullOrEmpty(item.InputGestureText))
            menuItem.InputGestureText = item.InputGestureText;
        else if (item.Hotkey is { Hotkey.IsValid: true } hotkeyInfo)
            menuItem.InputGestureText = hotkeyInfo.Hotkey.ToDisplayString();

        if (item.SubItems is { Count: > 0 } subItems)
        {
            PopulateItems(menuItem.Items, subItems, onInvoke, iconFontFamily);
        }
        else
        {
            menuItem.Click += (_, _) => onInvoke(item);
        }

        return menuItem;
    }

    private static object? CreateIcon(ContextMenuItem item, FontFamily? iconFontFamily)
    {
        if (item.Icon is { } imageSource)
        {
            return new Image
            {
                Width = 16,
                Height = 16,
                Source = imageSource,
                Stretch = Stretch.Uniform
            };
        }

        if (!string.IsNullOrEmpty(item.Glyph))
        {
            FontIcon icon = new() { Glyph = item.Glyph };
            if (iconFontFamily is not null)
                icon.FontFamily = iconFontFamily;
            return icon;
        }

        return null;
    }

    public static bool FocusFirstEnabledItem(ItemsControl menu)
    {
        foreach (object item in menu.Items)
        {
            if (item is MenuItem { IsEnabled: true } menuItem)
            {
                menuItem.Focus();
                return true;
            }
        }

        return false;
    }

    public static bool MoveFocus(ItemsControl menu, int direction)
    {
        List<MenuItem> enabledItems = [];
        int focusedIndex = -1;

        foreach (object item in menu.Items)
        {
            if (item is MenuItem { IsEnabled: true } menuItem)
            {
                if (menuItem.IsKeyboardFocused || menuItem.IsHighlighted)
                    focusedIndex = enabledItems.Count;

                enabledItems.Add(menuItem);
            }
        }

        if (enabledItems.Count == 0)
            return false;

        int nextIndex = focusedIndex < 0
            ? (direction >= 0 ? 0 : enabledItems.Count - 1)
            : ((focusedIndex + direction) % enabledItems.Count + enabledItems.Count) % enabledItems.Count;

        enabledItems[nextIndex].Focus();
        return true;
    }

    public static bool InvokeFocusedItem(ItemsControl menu)
    {
        foreach (object item in menu.Items)
        {
            if (item is MenuItem { IsEnabled: true } menuItem
                && (menuItem.IsKeyboardFocused || menuItem.IsHighlighted))
            {
                if (menuItem.HasItems)
                {
                    menuItem.IsSubmenuOpen = true;
                    FocusFirstEnabledItem(menuItem);
                }
                else
                {
                    menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menuItem));
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Handles Flow Launcher's configured navigation and dismissal hotkeys inside an open <see cref="ContextMenu"/>.
    /// </summary>
    public static bool HandlePreviewKeyDown(
        ContextMenu menu,
        KeyEventArgs e,
        Func<string, Hotkey> getHotkey)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed || key.IsModifierKey())
            return false;

        Hotkey pressed = new(key, Keyboard.Modifiers);
        bool isInSubmenu = Keyboard.FocusedElement is MenuItem focusedItem
            && LogicalTreeHelper.GetParent(focusedItem) is MenuItem;

        Hotkey hideMenuKey = getHotkey(CoreHotkeyIds.HideContextMenuId);
        if (hideMenuKey.IsValid && pressed == hideMenuKey)
        {
            if (isInSubmenu && pressed == new Hotkey(Key.Left))
                return false;

            e.Handled = true;
            menu.IsOpen = false;
            return true;
        }

        Hotkey escapeKey = getHotkey(CoreHotkeyIds.EscapeId);
        if (escapeKey.IsValid && pressed == escapeKey && pressed != new Hotkey(Key.Escape))
        {
            e.Handled = true;
            menu.IsOpen = false;
            return true;
        }

        ItemsControl activeMenu = isInSubmenu && Keyboard.FocusedElement is MenuItem subItem
            ? (ItemsControl)LogicalTreeHelper.GetParent(subItem)
            : menu;

        Hotkey nextKey = getHotkey(CoreHotkeyIds.SelectNextResultId);
        if (nextKey.IsValid && pressed == nextKey && pressed != new Hotkey(Key.Down))
        {
            e.Handled = true;
            MoveFocus(activeMenu, +1);
            return true;
        }

        Hotkey prevKey = getHotkey(CoreHotkeyIds.SelectPreviousResultId);
        if (prevKey.IsValid && pressed == prevKey && pressed != new Hotkey(Key.Up))
        {
            e.Handled = true;
            MoveFocus(activeMenu, -1);
            return true;
        }

        Hotkey openKey = getHotkey(CoreHotkeyIds.OpenResultId);
        if (openKey.IsValid && pressed == openKey && pressed != new Hotkey(Key.Return) && pressed != new Hotkey(Key.Space))
        {
            e.Handled = true;
            InvokeFocusedItem(activeMenu);
            return true;
        }

        return false;
    }
}

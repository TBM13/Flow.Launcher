using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.UI;

namespace Flow.Launcher.Helper;

internal static class ResultContextMenuHelper
{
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

        if (item.Hotkey is { Hotkey.IsValid: true } hotkeyInfo)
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
}

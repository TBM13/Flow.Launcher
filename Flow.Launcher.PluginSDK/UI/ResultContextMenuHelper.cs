using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.PluginSDK.UI;

public static class ResultContextMenuHelper
{
    /// <summary>
    /// Inheritable attached property controlling whether <see cref="MenuItem"/> keyboard focus borders
    /// are visible inside a context menu and its submenus.
    /// </summary>
    public static readonly DependencyProperty ShowKeyboardFocusVisualProperty =
        DependencyProperty.RegisterAttached(
            "ShowKeyboardFocusVisual",
            typeof(bool),
            typeof(ResultContextMenuHelper),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    private static readonly Style s_menuItemFocusVisualStyle = CreateMenuItemFocusVisualStyle();

    public static bool GetShowKeyboardFocusVisual(DependencyObject obj)
        => (bool)obj.GetValue(ShowKeyboardFocusVisualProperty);

    public static void SetShowKeyboardFocusVisual(DependencyObject obj, bool value)
        => obj.SetValue(ShowKeyboardFocusVisualProperty, value);

    private static Style CreateMenuItemFocusVisualStyle()
    {
        FrameworkElementFactory rect = new(typeof(Rectangle));
        rect.SetValue(Rectangle.RadiusXProperty, 4.0);
        rect.SetValue(Rectangle.RadiusYProperty, 4.0);
        rect.SetValue(Shape.StrokeThicknessProperty, 2.0);
        rect.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        rect.SetResourceReference(Shape.StrokeProperty, "KeyboardFocusBorderColorBrush");
        rect.SetBinding(UIElement.VisibilityProperty, new Binding
        {
            Path = new PropertyPath("AdornedElement.(0)", ShowKeyboardFocusVisualProperty),
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Adorner), 1),
            Converter = new BooleanToVisibilityConverter()
        });

        ControlTemplate template = new(typeof(Control)) { VisualTree = rect };
        template.Seal();

        Style style = new(typeof(Control));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Seal();
        return style;
    }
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

    /// <summary>
    /// Places a popup centered horizontally on its target and vertically at its midpoint,
    /// clamping within <paramref name="usableScreenArea"/> (physical pixels) so it never extends
    /// behind a visible auto-hide taskbar.
    /// </summary>
    public static CustomPopupPlacement[] PlaceCenteredInArea(
        Size popupSize,
        Size targetSize,
        Point targetScreenOrigin,
        Rect usableScreenArea)
    {
        Point desiredOffset = new((targetSize.Width - popupSize.Width) / 2, targetSize.Height / 2);
        return PlaceClampedInArea(popupSize, targetScreenOrigin, desiredOffset, usableScreenArea, PopupPrimaryAxis.Horizontal);
    }

    /// <summary>
    /// Places a popup at <paramref name="desiredOffset"/> relative to <paramref name="targetScreenOrigin"/>,
    /// clamping within <paramref name="usableScreenArea"/> (all in physical pixels).
    /// </summary>
    public static CustomPopupPlacement[] PlaceClampedInArea(
        Size popupSize,
        Point targetScreenOrigin,
        Point desiredOffset,
        Rect usableScreenArea,
        PopupPrimaryAxis primaryAxis = PopupPrimaryAxis.Horizontal)
    {
        if (usableScreenArea.IsEmpty)
            return [new CustomPopupPlacement(desiredOffset, primaryAxis)];

        double screenX = targetScreenOrigin.X + desiredOffset.X;
        double screenY = targetScreenOrigin.Y + desiredOffset.Y;

        if (screenX + popupSize.Width > usableScreenArea.Right)
            screenX = usableScreenArea.Right - popupSize.Width;
        if (screenX < usableScreenArea.Left)
            screenX = usableScreenArea.Left;

        if (screenY + popupSize.Height > usableScreenArea.Bottom)
            screenY = usableScreenArea.Bottom - popupSize.Height;
        if (screenY < usableScreenArea.Top)
            screenY = usableScreenArea.Top;

        Point clampedOffset = new(screenX - targetScreenOrigin.X, screenY - targetScreenOrigin.Y);
        return [new CustomPopupPlacement(clampedOffset, primaryAxis)];
    }

    /// <summary>
    /// Places a submenu popup beside its parent <see cref="MenuItem"/> (right side, flipping to left
    /// when space is insufficient) and clamps vertically within <paramref name="usableScreenArea"/>
    /// (all in physical pixels).
    /// </summary>
    public static CustomPopupPlacement[] PlaceSubmenuInArea(
        Size popupSize,
        Size parentSize,
        Point parentScreenOrigin,
        double verticalOffset,
        Rect usableScreenArea)
    {
        double screenY = parentScreenOrigin.Y + verticalOffset;
        if (!usableScreenArea.IsEmpty)
        {
            if (screenY + popupSize.Height > usableScreenArea.Bottom)
                screenY = usableScreenArea.Bottom - popupSize.Height;
            if (screenY < usableScreenArea.Top)
                screenY = usableScreenArea.Top;
        }

        double clampedOffsetY = screenY - parentScreenOrigin.Y;
        double rightScreenX = parentScreenOrigin.X + parentSize.Width;
        bool fitsOnRight = usableScreenArea.IsEmpty || rightScreenX + popupSize.Width <= usableScreenArea.Right;

        if (fitsOnRight)
            return [new CustomPopupPlacement(new Point(parentSize.Width, clampedOffsetY), PopupPrimaryAxis.Vertical)];

        double leftScreenX = parentScreenOrigin.X - popupSize.Width;
        if (!usableScreenArea.IsEmpty && leftScreenX < usableScreenArea.Left)
            leftScreenX = usableScreenArea.Left;

        return [new CustomPopupPlacement(new Point(leftScreenX - parentScreenOrigin.X, clampedOffsetY), PopupPrimaryAxis.Vertical)];
    }
    public static void PopulateItems(
        ItemCollection target,
        IReadOnlyList<ContextMenuItem> items,
        Action<ContextMenuItem> onInvoke,
        FontFamily? iconFontFamily = null,
        bool showExtended = false)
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

            if (item.IsExtendedOnly && !showExtended)
                continue;

            MenuItem? menuItem = CreateMenuItem(item, onInvoke, iconFontFamily, showExtended);
            if (menuItem is null)
                continue;

            if (pendingSeparator)
            {
                target.Add(new Separator());
                pendingSeparator = false;
            }

            target.Add(menuItem);
            hasAddedActionItem = true;
        }
    }

    private static MenuItem? CreateMenuItem(
        ContextMenuItem item,
        Action<ContextMenuItem> onInvoke,
        FontFamily? iconFontFamily,
        bool showExtended)
    {
        MenuItem menuItem = new FlowMenuItem
        {
            // Escape '_' so WPF AccessText renders underscores literally and never registers
            // access-key underlines or single-letter keyboard activation.
            Header = item.Header.Contains('_') ? item.Header.Replace("_", "__") : item.Header,
            IsEnabled = item.IsEnabled,
            Icon = CreateIcon(item, iconFontFamily),
            FocusVisualStyle = s_menuItemFocusVisualStyle
        };

        if (item.IsBold)
            menuItem.FontWeight = FontWeights.SemiBold;

        if (item.IsChecked)
            menuItem.IsChecked = true;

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

        if (item.LazySubItems is { } loadSubItems)
        {
            // Add a disabled placeholder so WPF treats this MenuItem as a SubmenuHeader (shows chevron and fires SubmenuOpened)
            menuItem.Items.Add(new FlowMenuItem { Header = "Loading...", IsEnabled = false });

            bool loaded = false;
            menuItem.SubmenuOpened += (_, e) =>
            {
                if (!ReferenceEquals(e.OriginalSource, menuItem))
                    return;

                if (!loaded)
                {
                    loaded = true;
                    IReadOnlyList<ContextMenuItem> loadedItems = loadSubItems();
                    PopulateItems(menuItem.Items, loadedItems, onInvoke, iconFontFamily, showExtended);

                    if (menuItem.Items.Count == 0)
                        menuItem.Items.Add(new FlowMenuItem { Header = "(Empty)", IsEnabled = false });
                }

                ScheduleSubmenuInitialFocus(menuItem);
            };
        }
        else if (item.SubItems is { Count: > 0 } subItems)
        {
            PopulateItems(menuItem.Items, subItems, onInvoke, iconFontFamily, showExtended);
            if (menuItem.Items.Count == 0)
                return null;

            menuItem.SubmenuOpened += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, menuItem))
                    ScheduleSubmenuInitialFocus(menuItem);
            };
        }
        else
        {
            menuItem.Click += (_, _) => onInvoke(item);
        }

        return menuItem;
    }

    private static void ScheduleSubmenuInitialFocus(MenuItem parentMenuItem)
    {
        if (!GetShowKeyboardFocusVisual(parentMenuItem))
            return;

        MenuItem? firstEnabled = FindFirstEnabledItem(parentMenuItem);
        if (firstEnabled is null)
            return;

        void TryFocusFirst()
        {
            if (parentMenuItem.IsSubmenuOpen
                && GetShowKeyboardFocusVisual(parentMenuItem)
                && !HasFocusedChild(parentMenuItem))
            {
                firstEnabled.Focus();
            }
        }

        if (firstEnabled.IsLoaded && firstEnabled.IsVisible)
        {
            TryFocusFirst();
            return;
        }

        // Freshly populated lazy submenu items aren't loaded/visible until PART_Popup finishes its
        // async visual tree hookup (after Loaded/Input priorities), so wait for the first item's Loaded event.
        if (!firstEnabled.IsLoaded)
        {
            RoutedEventHandler? onLoaded = null;
            onLoaded = (_, _) =>
            {
                firstEnabled.Loaded -= onLoaded;
                TryFocusFirst();
            };
            firstEnabled.Loaded += onLoaded;
        }
        else
        {
            parentMenuItem.Dispatcher.BeginInvoke(DispatcherPriority.Background, TryFocusFirst);
        }
    }

    private static MenuItem? FindFirstEnabledItem(ItemsControl menu)
    {
        foreach (object item in menu.Items)
        {
            if (item is MenuItem { IsEnabled: true } menuItem)
                return menuItem;
        }

        return null;
    }

    private static bool HasFocusedChild(ItemsControl menu)
    {
        foreach (object item in menu.Items)
        {
            if (item is MenuItem { IsKeyboardFocused: true })
                return true;
        }

        return false;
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
        if (FindFirstEnabledItem(menu) is { } first)
        {
            first.Focus();
            return true;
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

    public static ItemsControl GetActiveMenu(ContextMenu rootMenu)
        => Keyboard.FocusedElement is MenuItem focusedItem
           && LogicalTreeHelper.GetParent(focusedItem) is MenuItem parentMenuItem
            ? parentMenuItem
            : rootMenu;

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
        ItemsControl activeMenu = GetActiveMenu(menu);
        bool isInSubmenu = !ReferenceEquals(activeMenu, menu);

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

    internal static string GetMenuItemDisplayText(MenuItem item)
    {
        string text = item.Header?.ToString() ?? string.Empty;
        return text.Contains("__", StringComparison.Ordinal) ? text.Replace("__", "_") : text;
    }

    /// <summary>
    /// <see cref="MenuItem"/> subclass that inherits the default <see cref="MenuItem"/> Fluent theme
    /// style while suppressing synthetic <see cref="UIElement.MouseEnter"/>/<see cref="UIElement.MouseMove"/>
    /// hover selection while keyboard navigation is active and the mouse has not moved.
    /// </summary>
    private sealed class FlowMenuItem : MenuItem
    {
        private bool _suppressedMouseEnter;

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            if (GetShowKeyboardFocusVisual(this))
            {
                _suppressedMouseEnter = true;
                return;
            }

            _suppressedMouseEnter = false;
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            _suppressedMouseEnter = false;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (GetShowKeyboardFocusVisual(this))
                return;

            if (_suppressedMouseEnter)
            {
                _suppressedMouseEnter = false;
                base.OnMouseEnter(e);
            }

            base.OnMouseMove(e);
        }
    }
}

/// <summary>
/// Provides Windows Explorer-style incremental prefix type-ahead selection for <see cref="ContextMenu"/>
/// and its submenus.
/// </summary>
public sealed class ContextMenuTypeAhead(long timeoutMs = 1000)
{
    private const CompareOptions PrefixCompareOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    private string _buffer = string.Empty;
    private long _lastInputMs;
    private ItemsControl? _lastMenu;

    public bool IsActive => _buffer.Length > 0;

    public void Reset()
    {
        _buffer = string.Empty;
        _lastInputMs = 0;
        _lastMenu = null;
    }

    /// <summary>
    /// Processes typed text against <paramref name="activeMenu"/> and returns the matching enabled
    /// <see cref="MenuItem"/> to focus, or <see langword="null"/> if no item matches or the input was ignored.
    /// </summary>
    public MenuItem? HandleText(ItemsControl activeMenu, string text, long? nowMs = null)
    {
        if (string.IsNullOrEmpty(text) || char.IsControl(text[0]))
            return null;

        long now = nowMs ?? Environment.TickCount64;
        bool expired = _buffer.Length == 0
            || !ReferenceEquals(_lastMenu, activeMenu)
            || (now - _lastInputMs) > timeoutMs;

        // Ignore leading space when starting a fresh search so Space behaves normally when not mid-word
        if (expired && string.IsNullOrWhiteSpace(text))
            return null;

        List<MenuItem> enabledItems = [];
        int focusedIndex = -1;
        foreach (object item in activeMenu.Items)
        {
            if (item is MenuItem { IsEnabled: true } menuItem)
            {
                if (menuItem.IsKeyboardFocused || menuItem.IsHighlighted)
                    focusedIndex = enabledItems.Count;

                enabledItems.Add(menuItem);
            }
        }

        if (enabledItems.Count == 0)
            return null;

        CompareInfo compareInfo = CultureInfo.CurrentCulture.CompareInfo;
        string candidateBuffer = expired ? text : _buffer + text;

        // Try matching the full incremental prefix from the start of the menu
        MenuItem? match = FindFirstPrefixMatch(enabledItems, candidateBuffer, startIndex: 0, compareInfo);
        if (match is not null)
        {
            _buffer = candidateBuffer;
            _lastInputMs = now;
            _lastMenu = activeMenu;
            return match;
        }

        // Classic Explorer cycling: repeating the same single character (e.g. 'c', 'c') when nothing
        // starts with "cc" cycles to the next item starting with 'c'.
        if (!expired
            && _buffer.Length == 1
            && text.Length == 1
            && compareInfo.Compare(_buffer, text, PrefixCompareOptions) == 0)
        {
            int nextStart = focusedIndex >= 0 ? (focusedIndex + 1) % enabledItems.Count : 0;
            MenuItem? cycled = FindFirstPrefixMatch(enabledItems, _buffer, nextStart, compareInfo);
            _lastInputMs = now;
            _lastMenu = activeMenu;
            return cycled;
        }

        // Keep timestamp fresh even when no item matched the extended prefix
        _buffer = candidateBuffer;
        _lastInputMs = now;
        _lastMenu = activeMenu;
        return null;
    }

    private static MenuItem? FindFirstPrefixMatch(
        List<MenuItem> items,
        string prefix,
        int startIndex,
        CompareInfo compareInfo)
    {
        int count = items.Count;
        for (int offset = 0; offset < count; offset++)
        {
            MenuItem candidate = items[(startIndex + offset) % count];
            string displayText = ResultContextMenuHelper.GetMenuItemDisplayText(candidate);
            if (compareInfo.IsPrefix(displayText, prefix, PrefixCompareOptions))
                return candidate;
        }

        return null;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PowerLauncher.PluginSDK.Hotkeys;

namespace PowerLauncher.PluginSDK.UI;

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

    internal static Style MenuItemFocusVisualStyle { get; } = CreateMenuItemFocusVisualStyle();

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
        MenuItem menuItem = new NavigationMenuItem
        {
            // Escape '_' so WPF AccessText renders underscores literally and never registers
            // access-key underlines or single-letter keyboard activation.
            Header = item.Header.Contains('_') ? item.Header.Replace("_", "__") : item.Header,
            IsEnabled = item.IsEnabled,
            FontWeight = item.IsBold ? FontWeights.SemiBold : FontWeights.Normal,
            Icon = CreateIcon(item, iconFontFamily),
            FocusVisualStyle = MenuItemFocusVisualStyle
        };

        if (item.IsCheckable)
            menuItem.IsCheckable = true;

        if (item.IsChecked)
            menuItem.IsChecked = true;

        if (item.StaysOpenOnClick)
            menuItem.StaysOpenOnClick = true;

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
            menuItem.Items.Add(new NavigationMenuItem { Header = "Loading...", IsEnabled = false });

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
                        menuItem.Items.Add(new NavigationMenuItem { Header = "(Empty)", IsEnabled = false });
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

    internal static void ScheduleSubmenuInitialFocus(MenuItem parentMenuItem)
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

    public static bool FocusFirstEnabledItem(ItemsControl menu) => FocusEdgeItem(menu, first: true);

    public static bool FocusEdgeItem(ItemsControl menu, bool first)
    {
        List<MenuItem> enabledItems = GetEnabledItems(menu, out _);
        if (enabledItems.Count == 0)
            return false;

        MenuItem target = first ? enabledItems[0] : enabledItems[^1];
        target.BringIntoView();
        target.Focus();
        return true;
    }

    public static bool MoveFocus(ItemsControl menu, int direction)
    {
        List<MenuItem> enabledItems = GetEnabledItems(menu, out int focusedIndex);
        if (enabledItems.Count == 0)
            return false;

        int nextIndex = focusedIndex < 0
            ? (direction >= 0 ? 0 : enabledItems.Count - 1)
            : ((focusedIndex + direction) % enabledItems.Count + enabledItems.Count) % enabledItems.Count;

        MenuItem target = enabledItems[nextIndex];
        target.BringIntoView();
        target.Focus();
        return true;
    }

    public static bool MoveFocusByPage(ItemsControl menu, int direction, int pageSize = NavigationHelper.DefaultPageSize)
    {
        List<MenuItem> enabledItems = GetEnabledItems(menu, out int focusedIndex);
        if (enabledItems.Count == 0)
            return false;

        int delta = direction >= 0 ? pageSize : -pageSize;
        int nextIndex = focusedIndex < 0
            ? (direction >= 0 ? 0 : enabledItems.Count - 1)
            : Math.Clamp(focusedIndex + delta, 0, enabledItems.Count - 1);

        MenuItem target = enabledItems[nextIndex];
        target.BringIntoView();
        target.Focus();
        return true;
    }

    internal static MenuItem? GetFocusedEnabledItem(ItemsControl menu)
    {
        List<MenuItem> enabledItems = GetEnabledItems(menu, out int focusedIndex);
        return focusedIndex >= 0 && focusedIndex < enabledItems.Count
            ? enabledItems[focusedIndex]
            : null;
    }

    internal static List<MenuItem> GetEnabledItems(ItemsControl menu, out int focusedIndex)
    {
        List<MenuItem> enabledItems = [];
        focusedIndex = -1;

        for (int i = 0; i < menu.Items.Count; i++)
        {
            MenuItem? menuItem = menu.Items[i] as MenuItem
                ?? menu.ItemContainerGenerator.ContainerFromIndex(i) as MenuItem;

            if (menuItem is not { IsEnabled: true })
                continue;

            if (menuItem.IsKeyboardFocused || menuItem.IsHighlighted)
                focusedIndex = enabledItems.Count;

            enabledItems.Add(menuItem);
        }

        return enabledItems;
    }

    public static bool InvokeFocusedItem(ItemsControl menu, ContextMenu? rootMenu = null)
    {
        if (GetFocusedEnabledItem(menu) is not { } menuItem)
            return false;

        if (menuItem.HasItems)
        {
            menuItem.IsSubmenuOpen = true;
            ScheduleSubmenuInitialFocus(menuItem);
            return true;
        }

        if (menuItem.IsCheckable)
            menuItem.IsChecked = !menuItem.IsChecked;

        if (rootMenu is not null && !menuItem.StaysOpenOnClick)
            rootMenu.IsOpen = false;

        menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menuItem));

        if (menuItem.Command is { } command)
        {
            IInputElement? target = menuItem.CommandTarget ?? rootMenu?.PlacementTarget as IInputElement;
            if (command is RoutedCommand routedCommand)
            {
                if (routedCommand.CanExecute(menuItem.CommandParameter, target))
                    routedCommand.Execute(menuItem.CommandParameter, target);
            }
            else if (command.CanExecute(menuItem.CommandParameter))
            {
                command.Execute(menuItem.CommandParameter);
            }
        }

        return true;
    }

    public static ItemsControl GetActiveMenu(ContextMenu rootMenu)
        => Keyboard.FocusedElement is MenuItem focusedItem
           && LogicalTreeHelper.GetParent(focusedItem) is MenuItem parentMenuItem
            ? parentMenuItem
            : rootMenu;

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
    private sealed class NavigationMenuItem : MenuItem
    {
        private bool _suppressedMouseEnter;

        public NavigationMenuItem()
        {
            // Prevent TextElement.FontWeight from inheriting from a bold parent MenuItem into its submenu items.
            FontWeight = FontWeights.Normal;
        }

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

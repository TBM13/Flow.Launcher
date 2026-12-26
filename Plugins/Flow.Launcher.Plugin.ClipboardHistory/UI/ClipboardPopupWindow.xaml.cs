using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Flow.Launcher.Interop;
using Flow.Launcher.Interop.Hardware;
using Flow.Launcher.Plugin.ClipboardHistory.Core;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.Plugin.ClipboardHistory.UI;

public partial class ClipboardPopupWindow : Window
{
    private static readonly DependencyProperty ThemeProbeBrushProperty = DependencyProperty.Register(
        nameof(ThemeProbeBrush),
        typeof(Brush),
        typeof(ClipboardPopupWindow),
        new PropertyMetadata(null, static (d, _) => ((ClipboardPopupWindow)d).ApplyBackdrop()));

    private readonly Func<IHotkeyAPI?> _getHotkeyApi;
    private readonly Func<ClipboardEntry, DataObject?> _createDragData;
    private HwndSource? _hwndSource;
    private bool _isArrowKeyPressed;
    private bool _isShowing;
    private bool _isContextMenuOpen;
    private bool _openedContextMenuViaKeyboard;
    private bool _isDragging;
    private bool _mouseDownOnItem;
    private Point _dragStart;
    private ClipboardPopupItemViewModel? _dragCandidate;

    public ClipboardPopupViewModel ViewModel { get; }

    /// <summary>
    /// Set to true by the plugin during shutdown so the reusable popup window closes cleanly instead of hiding.
    /// </summary>
    public bool AllowClose { get; set; }

    private Brush? ThemeProbeBrush
    {
        get => (Brush?)GetValue(ThemeProbeBrushProperty);
        set => SetValue(ThemeProbeBrushProperty, value);
    }

    public ClipboardPopupWindow(
        ClipboardPopupViewModel viewModel,
        Func<IHotkeyAPI?> getHotkeyApi,
        Func<ClipboardEntry, DataObject?> createDragData)
    {
        ViewModel = viewModel;
        _getHotkeyApi = getHotkeyApi;
        _createDragData = createDragData;
        DataContext = viewModel;
        InitializeComponent();
        WindowHelper.CloakUntilRendered(this);

        SetResourceReference(ThemeProbeBrushProperty, "TextFillColorPrimaryBrush");

        if (!WindowHelper.SupportsMica)
        {
            RootBorder.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
            RootBorder.SetResourceReference(Border.BorderBrushProperty, "SurfaceStrokeColorDefaultBrush");
            RootBorder.BorderThickness = new Thickness(1);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != 0)
        {
            WindowHelper.HideFromAltTab(hwnd);
            WindowHelper.DisableControlBox(hwnd);
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);
        }

        ApplyBackdrop();
    }

    private static nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WindowHelper.WM_NCLBUTTONDBLCLK)
        {
            handled = true;
        }
        else if (msg == WindowHelper.WM_SYSCOMMAND)
        {
            int command = wParam.ToInt32() & 0xFFF0;
            if (command is WindowHelper.SC_MAXIMIZE or WindowHelper.SC_MINIMIZE)
                handled = true;
        }

        return 0;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyBackdrop();
    }

    private void ApplyBackdrop()
    {
        if (!WindowHelper.SupportsMica)
            return;

        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0)
            return;

        bool isDark = ThemeHelper.IsDarkTheme(this);
        if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: not null } source)
            source.CompositionTarget.BackgroundColor = Colors.Transparent;

        WindowHelper.EnableWindowMica(hwnd, isDark);
    }

    public void ShowAtCursor(nint previousForegroundHwnd)
    {
        _isShowing = true;
        _isArrowKeyPressed = false;
        _isContextMenuOpen = false;
        try
        {
            ViewModel.IsPopupVisible = true;
            ViewModel.ResetAndRefresh(previousForegroundHwnd);

            PositionAtCursor();

            if (!IsVisible)
                Show();

            // Re-position after Show() in case the target monitor has a different DPI scale
            PositionAtCursor();
            ApplyBackdrop();

            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;

            Topmost = true;
            Activate();
            FocusSearchBox();

            if (EntriesListBox.SelectedItem is not null)
                EntriesListBox.ScrollIntoView(EntriesListBox.SelectedItem);
        }
        finally
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                _isShowing = false;
                if (IsVisible)
                    FocusSearchBox();
            });
        }
    }

    public void HidePopup()
    {
        _isArrowKeyPressed = false;
        _isContextMenuOpen = false;
        _mouseDownOnItem = false;
        _dragCandidate = null;
        ViewModel.IsPopupVisible = false;
        if (IsVisible)
            Hide();
        ViewModel.ClearDisplayedItems();
    }

    private void PositionAtCursor()
    {
        MonitorInfo? monitor = null;
        try
        {
            monitor = MonitorHelper.GetCursorDisplayMonitor();
        }
        catch
        {
        }

        monitor ??= MonitorHelper.GetPrimaryDisplayMonitor();

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        int physW = (int)Math.Round(Width * scaleX);
        int physH = (int)Math.Round(Height * scaleY);

        int cursorX;
        int cursorY;
        if (!WindowHelper.TryGetCursorPositionPhysical(out cursorX, out cursorY))
        {
            cursorX = (int)Math.Round(monitor.WorkingArea.Left + ((monitor.WorkingArea.Width - physW) * 0.5));
            cursorY = (int)Math.Round(monitor.WorkingArea.Top + ((monitor.WorkingArea.Height - physH) * 0.5));
        }

        (int x, int y) = PopupPositionCalculator.CalculatePhysicalPosition(
            cursorX,
            cursorY,
            physW,
            physH,
            monitor.WorkingArea);

        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != 0)
        {
            WindowHelper.SetWindowPositionPhysical(hwnd, x, y, topmost: true);
        }
        else
        {
            Left = x / scaleX;
            Top = y / scaleY;
        }
    }

    private void FocusSearchBox()
    {
        if (SearchTextBox.IsVisible)
        {
            SearchTextBox.Focus();
            Keyboard.Focus(SearchTextBox);
            SearchTextBox.CaretIndex = SearchTextBox.Text.Length;
        }
        else
        {
            Focus();
            Keyboard.Focus(this);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            HidePopup();
            return;
        }

        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        ViewModel.IsPopupVisible = false;
        ViewModel.ClearDisplayedItems();
        ViewModel.Detach();
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (_isShowing || _isContextMenuOpen || _isDragging)
            return;

        HidePopup();
    }

    private void Window_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!SearchTextBox.IsKeyboardFocusWithin)
            FocusSearchBox();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed || key.IsModifierKey())
            return;

        Hotkey pressed = new(key, Keyboard.Modifiers);

        // Navigation & core action keys — read dynamically from Flow Launcher's configured hotkeys
        if (MatchesCoreHotkey(pressed, CoreHotkeyIds.EscapeId, new Hotkey(Key.Escape)))
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(ViewModel.SearchText))
            {
                ViewModel.SearchText = string.Empty;
                FocusSearchBox();
            }
            else
            {
                HidePopup();
            }
            return;
        }

        if (MatchesCoreHotkey(pressed, CoreHotkeyIds.OpenResultId, new Hotkey(Key.Return)))
        {
            e.Handled = true;
            if (ViewModel.SelectedItem is not null)
            {
                HidePopup();
                ViewModel.ActivateSelected(copyOnly: false);
            }
            return;
        }

        if (MatchesCoreHotkey(pressed, CoreHotkeyIds.SelectNextResultId, new Hotkey(Key.Down)))
        {
            e.Handled = true;
            _isArrowKeyPressed = true;
            ViewModel.SelectNext();
            return;
        }

        if (MatchesCoreHotkey(pressed, CoreHotkeyIds.SelectPreviousResultId, new Hotkey(Key.Up)))
        {
            e.Handled = true;
            _isArrowKeyPressed = true;
            ViewModel.SelectPrevious();
            return;
        }

        if (MatchesCoreHotkey(pressed, CoreHotkeyIds.SelectNextPageId, new Hotkey(Key.PageDown)))
        {
            e.Handled = true;
            ViewModel.SelectNextPage();
            return;
        }

        if (MatchesCoreHotkey(pressed, CoreHotkeyIds.SelectPreviousPageId, new Hotkey(Key.PageUp)))
        {
            e.Handled = true;
            ViewModel.SelectPreviousPage();
            return;
        }

        if (MatchesCoreHotkey(pressed, CoreHotkeyIds.SelectFirstResultId, new Hotkey(Key.Home)))
        {
            e.Handled = true;
            ViewModel.SelectFirst();
            return;
        }

        if (MatchesCoreHotkey(pressed, CoreHotkeyIds.SelectLastResultId, new Hotkey(Key.End)))
        {
            e.Handled = true;
            ViewModel.SelectLast();
            return;
        }

        // Open selected item's context menu using Flow Launcher's configured ShowContextMenu hotkey (Right arrow by default)
        Hotkey showMenuKey = ResolveCoreHotkey(CoreHotkeyIds.ShowContextMenuId, new Hotkey(Key.Right));
        if (showMenuKey.IsValid && pressed == showMenuKey && !_isContextMenuOpen && ViewModel.SelectedItem is not null)
        {
            bool allowOpen = showMenuKey.Modifiers != ModifierKeys.None
                || showMenuKey.MainKey != Key.Right
                || !SearchTextBox.IsVisible
                || SearchTextBox.CaretIndex == SearchTextBox.Text.Length;

            if (allowOpen && TryOpenSelectedItemContextMenu())
            {
                e.Handled = true;
                return;
            }
        }

        // Ctrl+P toggles pin on selected entry
        if (pressed == new Hotkey(Key.P, ModifierKeys.Control))
        {
            e.Handled = true;
            ViewModel.TogglePin(ViewModel.SelectedItem);
            return;
        }

        // Delete removes selected entry when search box is empty (or Shift+Delete anytime)
        if (pressed == new Hotkey(Key.Delete, ModifierKeys.Shift)
            || (pressed == new Hotkey(Key.Delete) && string.IsNullOrEmpty(SearchTextBox.Text)))
        {
            e.Handled = true;
            ViewModel.DeleteItem(ViewModel.SelectedItem);
            return;
        }

        // Ctrl+C when search box isn't focused still copies selected entry without pasting
        if (pressed == new Hotkey(Key.C, ModifierKeys.Control) && !SearchTextBox.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            CopySelectedOnlyAndHide();
        }
    }

    private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (!_isArrowKeyPressed)
            return;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        Key nextKey = ResolveCoreHotkey(CoreHotkeyIds.SelectNextResultId, new Hotkey(Key.Down)).MainKey;
        Key prevKey = ResolveCoreHotkey(CoreHotkeyIds.SelectPreviousResultId, new Hotkey(Key.Up)).MainKey;

        if (key == nextKey || key == prevKey)
            _isArrowKeyPressed = false;
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_isArrowKeyPressed)
            e.Handled = true;
    }

    private void SearchTextBox_OnCopy(object sender, ExecutedRoutedEventArgs e)
    {
        if (SearchTextBox.SelectionLength > 0)
        {
            SearchTextBox.Copy();
            return;
        }

        CopySelectedOnlyAndHide();
    }

    private void CopySelectedOnlyAndHide()
    {
        if (ViewModel.SelectedItem is null)
            return;

        HidePopup();
        ViewModel.ActivateSelected(copyOnly: true);
    }

    private bool MatchesCoreHotkey(Hotkey pressed, string hotkeyId, Hotkey fallback)
    {
        Hotkey configured = ResolveCoreHotkey(hotkeyId, fallback);
        return configured.IsValid && pressed == configured;
    }

    private Hotkey ResolveCoreHotkey(string hotkeyId, Hotkey fallback)
    {
        IHotkeyAPI? api = _getHotkeyApi();
        if (api is null)
            return fallback;

        Hotkey assigned = api.GetHotkey(hotkeyId);
        return assigned.IsValid ? assigned : default;
    }

    private void EntriesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is not null)
            EntriesListBox.ScrollIntoView(EntriesListBox.SelectedItem);
    }

    private void ListBoxItem_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_isArrowKeyPressed)
            return;

        if (sender is ListBoxItem { DataContext: ClipboardPopupItemViewModel item })
        {
            ViewModel.SelectedItem = item;
            ViewModel.SelectedIndex = ViewModel.Items.IndexOf(item);
        }
    }

    private void ListBoxItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: ClipboardPopupItemViewModel item })
        {
            _mouseDownOnItem = true;
            _dragCandidate = item;
            _dragStart = e.GetPosition(null);
        }
        else
        {
            _mouseDownOnItem = false;
            _dragCandidate = null;
        }
    }

    private void ListBoxItem_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is null)
        {
            _dragCandidate = null;
            _mouseDownOnItem = false;
            return;
        }

        Point current = e.GetPosition(null);
        Vector diff = _dragStart - current;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        ClipboardEntry entry = _dragCandidate.Entry;
        _dragCandidate = null;
        _mouseDownOnItem = false;

        DataObject? data;
        try
        {
            data = _createDragData(entry);
        }
        catch
        {
            return;
        }

        if (data is null)
            return;

        _isDragging = true;
        try
        {
            if (IsVisible)
                Hide();

            DragDrop.DoDragDrop(this, data, DragDropEffects.Copy);
        }
        catch
        {
        }
        finally
        {
            _isDragging = false;
            HidePopup();
        }
    }

    private void ListBoxItem_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        bool wasMouseDown = _mouseDownOnItem;
        _mouseDownOnItem = false;
        _dragCandidate = null;

        if (wasMouseDown && sender is ListBoxItem { DataContext: ClipboardPopupItemViewModel item })
        {
            e.Handled = true;
            HidePopup();
            ViewModel.ActivateItem(item, copyOnly: false);
        }
    }

    private void ListBoxItem_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: ClipboardPopupItemViewModel item })
        {
            ViewModel.SelectedItem = item;
            ViewModel.SelectedIndex = ViewModel.Items.IndexOf(item);
        }
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearAll();
        FocusSearchBox();
    }

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SearchText = string.Empty;
        FocusSearchBox();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        HidePopup();
    }

    private bool TryOpenSelectedItemContextMenu()
    {
        if (ViewModel.SelectedItem is not { } selected)
            return false;

        EntriesListBox.ScrollIntoView(selected);
        ListBoxItem? container = EntriesListBox.ItemContainerGenerator.ContainerFromItem(selected) as ListBoxItem;
        if (container is null)
        {
            EntriesListBox.UpdateLayout();
            container = EntriesListBox.ItemContainerGenerator.ContainerFromItem(selected) as ListBoxItem;
        }

        if (container is null)
            return false;

        ContextMenu? menu = FindDescendantContextMenu(container);
        if (menu is null)
            return false;

        _openedContextMenuViaKeyboard = true;
        menu.PlacementTarget = container;
        menu.Placement = PlacementMode.Right;
        menu.IsOpen = true;
        return true;
    }

    private void ItemContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        _isContextMenuOpen = true;

        if (_openedContextMenuViaKeyboard && sender is ContextMenu menu)
        {
            _openedContextMenuViaKeyboard = false;
            foreach (object item in menu.Items)
            {
                if (item is MenuItem { IsEnabled: true } firstMenuItem)
                {
                    firstMenuItem.Focus();
                    break;
                }
            }
        }
    }

    private void ItemContextMenu_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed || key.IsModifierKey())
            return;

        Hotkey pressed = new(key, Keyboard.Modifiers);
        if (MatchesCoreHotkey(pressed, CoreHotkeyIds.HideContextMenuId, new Hotkey(Key.Left))
            || MatchesCoreHotkey(pressed, CoreHotkeyIds.EscapeId, new Hotkey(Key.Escape)))
        {
            e.Handled = true;
            if (sender is ContextMenu menu)
                menu.IsOpen = false;
        }
    }

    private void ItemContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        _isContextMenuOpen = false;
        _openedContextMenuViaKeyboard = false;

        if (sender is ContextMenu menu)
        {
            menu.ClearValue(ContextMenu.PlacementProperty);
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
        }

        if (!IsVisible)
            return;

        if (!IsActive)
            HidePopup();
        else
            FocusSearchBox();
    }

    private void ContextMenuCopyOnly_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ClipboardPopupItemViewModel item })
        {
            HidePopup();
            ViewModel.ActivateItem(item, copyOnly: true);
        }
    }

    private void ContextMenuPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ClipboardPopupItemViewModel item })
            ViewModel.TogglePin(item);
    }

    private void ContextMenuDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ClipboardPopupItemViewModel item })
            ViewModel.DeleteItem(item);
    }

    private static ContextMenu? FindDescendantContextMenu(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { ContextMenu: { } menu })
                return menu;

            if (FindDescendantContextMenu(child) is { } nested)
                return nested;
        }

        return null;
    }
}

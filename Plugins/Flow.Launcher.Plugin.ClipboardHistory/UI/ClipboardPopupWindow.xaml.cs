using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Flow.Launcher.Interop;
using Flow.Launcher.Interop.Hardware;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.Plugin.ClipboardHistory.Core;
using Flow.Launcher.Plugin.ClipboardHistory.Preview;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.UI;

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
    private readonly ContextMenu _entryContextMenu;
    private HwndSource? _hwndSource;
    private ClipboardPreviewPanel? _activePreviewPanel;
    private bool _isArrowKeyPressed;
    private bool _isShowing;
    private bool _isContextMenuOpen;
    private bool _isDragging;
    private bool _mouseDownOnItem;
    private Point _lastMousePos;
    private Point _dragStart;
    private ClipboardPopupItemViewModel? _dragCandidate;
    private ClipboardPopupItemViewModel? _rightMouseDownItem;

    private bool IsInlinePreviewOpen => _activePreviewPanel is not null;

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
        _entryContextMenu = (ContextMenu)FindResource("EntryContextMenu");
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
        CloseInlinePreview(restoreFocus: false);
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
                {
                    _lastMousePos = Mouse.GetPosition(this);
                    if (!IsInlinePreviewOpen)
                        FocusSearchBox();
                }
            });
        }
    }

    public void HidePopup()
    {
        CloseEntryContextMenu();
        CloseInlinePreview(restoreFocus: false);
        _isArrowKeyPressed = false;
        _mouseDownOnItem = false;
        _dragCandidate = null;
        _rightMouseDownItem = null;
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

        CloseEntryContextMenu();
        CloseInlinePreview(restoreFocus: false);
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
        if (IsInlinePreviewOpen)
            return;

        if (!SearchTextBox.IsKeyboardFocusWithin)
            FocusSearchBox();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed || key.IsModifierKey())
            return;

        Hotkey pressed = new(key, Keyboard.Modifiers);

        if (IsInlinePreviewOpen)
        {
            HandleInlinePreviewKeyDown(pressed, e);
            return;
        }

        // Navigation keys — built-in primary keys + any user-configured extra hotkeys
        if (TryResolveNavigation(pressed, out NavigationAction navAction, out bool isFixed))
        {
            switch (navAction)
            {
                case NavigationAction.Cancel:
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

                case NavigationAction.Confirm:
                    e.Handled = true;
                    if (ViewModel.SelectedItem is not null)
                    {
                        HidePopup();
                        ViewModel.ActivateSelected(copyOnly: false);
                    }
                    return;

                case NavigationAction.SelectNext:
                    e.Handled = true;
                    _isArrowKeyPressed = true;
                    SyncStationaryMousePosition();
                    ViewModel.SelectNext();
                    return;

                case NavigationAction.SelectPrevious:
                    e.Handled = true;
                    _isArrowKeyPressed = true;
                    SyncStationaryMousePosition();
                    ViewModel.SelectPrevious();
                    return;

                case NavigationAction.SelectNextPage:
                    e.Handled = true;
                    SyncStationaryMousePosition();
                    ViewModel.SelectNextPage();
                    return;

                case NavigationAction.SelectPreviousPage:
                    e.Handled = true;
                    SyncStationaryMousePosition();
                    ViewModel.SelectPreviousPage();
                    return;

                case NavigationAction.SelectFirst:
                    e.Handled = true;
                    SyncStationaryMousePosition();
                    ViewModel.SelectFirst();
                    return;

                case NavigationAction.SelectLast:
                    e.Handled = true;
                    SyncStationaryMousePosition();
                    ViewModel.SelectLast();
                    return;

                case NavigationAction.OpenContextMenu:
                    if (!_isContextMenuOpen && ViewModel.SelectedItem is not null)
                    {
                        bool allowOpen = !isFixed
                            || !SearchTextBox.IsVisible
                            || SearchTextBox.CaretIndex == SearchTextBox.Text.Length;

                        if (allowOpen && TryOpenSelectedItemContextMenu())
                        {
                            e.Handled = true;
                            return;
                        }
                    }
                    break;
            }
        }

        if (MatchesAppHotkey(pressed, CoreHotkeyIds.TogglePreviewId, new Hotkey(Key.F1)))
        {
            e.Handled = true;
            if (ViewModel.SelectedItem is { } selected)
                OpenInlinePreview(selected.Entry);
            return;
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
        IHotkeyAPI? api = _getHotkeyApi();
        Key nextExtraKey = api?.GetHotkey(CoreHotkeyIds.SelectNextResultId).MainKey ?? Key.None;
        Key prevExtraKey = api?.GetHotkey(CoreHotkeyIds.SelectPreviousResultId).MainKey ?? Key.None;

        if (key is Key.Down or Key.Up || key == nextExtraKey || key == prevExtraKey)
            _isArrowKeyPressed = false;
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_isArrowKeyPressed || _isContextMenuOpen)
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

    private bool TryResolveNavigation(Hotkey pressed, out NavigationAction action, out bool isFixed)
    {
        IHotkeyAPI? api = _getHotkeyApi();
        if (api is not null)
            return api.TryResolveNavigation(pressed, out action, out isFixed);

        isFixed = NavigationHotkeys.TryMatchPrimary(pressed, out action);
        return isFixed;
    }

    private bool MatchesAppHotkey(Hotkey pressed, string hotkeyId, Hotkey fallback)
    {
        Hotkey configured = ResolveAppHotkey(hotkeyId, fallback);
        return configured.IsValid && pressed == configured;
    }

    private Hotkey ResolveAppHotkey(string hotkeyId, Hotkey fallback)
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

    private void HandleInlinePreviewKeyDown(Hotkey pressed, KeyEventArgs e)
    {
        if (_activePreviewPanel is not { } panel)
            return;

        if (MatchesAppHotkey(pressed, CoreHotkeyIds.TogglePreviewId, new Hotkey(Key.F1)))
        {
            e.Handled = true;
            CloseInlinePreview(restoreFocus: true);
            return;
        }

        if (TryResolveNavigation(pressed, out NavigationAction navAction, out _))
        {
            if (navAction == NavigationAction.Cancel)
            {
                e.Handled = true;
                CloseInlinePreview(restoreFocus: true);
                return;
            }

            // Let Shift-modified navigation keys flow natively to the read-only TextBox for keyboard text selection
            if (panel.IsTextPreview && pressed.Modifiers.HasFlag(ModifierKeys.Shift))
                return;

            switch (navAction)
            {
                case NavigationAction.SelectNext:
                    if (panel.ScrollDown())
                        e.Handled = true;
                    return;

                case NavigationAction.SelectPrevious:
                    if (panel.ScrollUp())
                        e.Handled = true;
                    return;

                case NavigationAction.SelectNextPage:
                    e.Handled = true;
                    panel.ScrollPageDown();
                    return;

                case NavigationAction.SelectPreviousPage:
                    e.Handled = true;
                    panel.ScrollPageUp();
                    return;

                case NavigationAction.SelectFirst:
                    e.Handled = true;
                    panel.ScrollToTop();
                    return;

                case NavigationAction.SelectLast:
                    e.Handled = true;
                    panel.ScrollToBottom();
                    return;

                case NavigationAction.Confirm:
                    e.Handled = true;
                    ClipboardEntry entry = panel.Entry;
                    HidePopup();
                    ViewModel.ActivateItem(new ClipboardPopupItemViewModel(entry, DateTimeOffset.Now), copyOnly: false);
                    return;
            }
        }

        if (pressed == new Hotkey(Key.C, ModifierKeys.Control))
        {
            if (panel.CopySelectedText())
            {
                e.Handled = true;
                return;
            }

            e.Handled = true;
            ClipboardEntry entry = panel.Entry;
            HidePopup();
            ViewModel.ActivateItem(new ClipboardPopupItemViewModel(entry, DateTimeOffset.Now), copyOnly: true);
        }
    }

    private void OpenInlinePreview(ClipboardEntry entry)
    {
        ClipboardPreviewPanel panel = new(entry, contentMargin: new Thickness(10, 0, 10, 10));
        _activePreviewPanel = panel;
        InlinePreviewHost.Content = panel;
        InlinePreviewTitle.Text = entry.Kind switch
        {
            ClipboardEntryKind.Image => "Image Preview",
            ClipboardEntryKind.Files => "Files Preview",
            _ => "Text Preview"
        };

        ListViewContainer.Visibility = Visibility.Collapsed;
        InlinePreviewContainer.Visibility = Visibility.Visible;

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (ReferenceEquals(_activePreviewPanel, panel) && IsVisible)
                panel.FocusForKeyboardNavigation();
        });
    }

    private void CloseInlinePreview(bool restoreFocus)
    {
        if (_activePreviewPanel is null && InlinePreviewContainer.Visibility != Visibility.Visible)
            return;

        _activePreviewPanel = null;
        InlinePreviewHost.Content = null;
        InlinePreviewContainer.Visibility = Visibility.Collapsed;
        ListViewContainer.Visibility = Visibility.Visible;

        if (restoreFocus && IsVisible)
        {
            SyncStationaryMousePosition();
            FocusSearchBox();
        }
    }

    private void PreviewBackButton_Click(object sender, RoutedEventArgs e)
    {
        CloseInlinePreview(restoreFocus: true);
    }

    private void SyncStationaryMousePosition()
    {
        _lastMousePos = Mouse.GetPosition(this);
    }

    private void ListBoxItem_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element)
            return;

        element.DataContextChanged -= ListBoxItem_DataContextChanged;
        element.DataContextChanged += ListBoxItem_DataContextChanged;
        LoadItemIcon(element);
    }

    private void ListBoxItem_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
            element.DataContextChanged -= ListBoxItem_DataContextChanged;
    }

    private void ListBoxItem_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is FrameworkElement element)
            LoadItemIcon(element);
    }

    private static void LoadItemIcon(FrameworkElement element)
    {
        if (element.DataContext is ClipboardPopupItemViewModel item)
            _ = item.LoadFileIconAsync();
    }

    private void ListBoxItem_MouseEnter(object sender, MouseEventArgs e)
    {
        _lastMousePos = e.GetPosition(this);
    }

    private void ListBoxItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isArrowKeyPressed || _isContextMenuOpen)
            return;

        Point current = e.GetPosition(this);
        if (_lastMousePos != current && sender is ListBoxItem { DataContext: ClipboardPopupItemViewModel item })
        {
            if (!ReferenceEquals(ViewModel.SelectedItem, item))
            {
                ViewModel.SelectedItem = item;
                ViewModel.SelectedIndex = ViewModel.Items.IndexOf(item);
            }

            _lastMousePos = current;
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

    private void EntriesListBox_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Suppress built-in descendant context menus (such as ScrollBar's default scroll menu)
        e.Handled = true;
    }

    private void EntriesListBox_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        ClipboardPopupItemViewModel? item = FindPopupItemViewModel(e.OriginalSource as DependencyObject);
        _rightMouseDownItem = item;
        if (item is not null)
        {
            ViewModel.SelectedItem = item;
            ViewModel.SelectedIndex = ViewModel.Items.IndexOf(item);
        }

        e.Handled = true;
    }

    private void EntriesListBox_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        ClipboardPopupItemViewModel? downItem = _rightMouseDownItem;
        _rightMouseDownItem = null;
        e.Handled = true;

        if (downItem is null)
            return;

        ClipboardPopupItemViewModel? item = FindPopupItemViewModel(e.OriginalSource as DependencyObject);
        if (item is null)
            return;

        ViewModel.SelectedItem = item;
        ViewModel.SelectedIndex = ViewModel.Items.IndexOf(item);
        Point clickScreenPoint = EntriesListBox.PointToScreen(e.GetPosition(EntriesListBox));
        OpenContextMenu(item, clickScreenPoint, openedViaKeyboard: false);
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsInlinePreviewOpen)
            CloseInlinePreview(restoreFocus: false);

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

        return OpenContextMenu(selected, clickScreenPoint: null, openedViaKeyboard: true);
    }

    private bool OpenContextMenu(
        ClipboardPopupItemViewModel item,
        Point? clickScreenPoint,
        bool openedViaKeyboard)
    {
        string previewGesture = ResolveAppHotkey(CoreHotkeyIds.TogglePreviewId, new Hotkey(Key.F1)).ToDisplayString();

        ContextMenuItem[] menuItems =
        [
            new ContextMenuItem
            {
                Header = "Preview",
                Glyph = "\uE890",
                InputGestureText = previewGesture,
                Action = _ =>
                {
                    OpenInlinePreview(item.Entry);
                    return false;
                }
            },
            new ContextMenuItem
            {
                Header = "Copy",
                Glyph = "\uE8C8",
                InputGestureText = "Ctrl+C",
                Action = _ =>
                {
                    HidePopup();
                    ViewModel.ActivateItem(item, copyOnly: true);
                    return false;
                }
            },
            ContextMenuItem.Separator,
            new ContextMenuItem
            {
                Header = item.PinMenuHeader,
                Glyph = item.IsPinned ? "\uE77A" : "\uE718",
                InputGestureText = "Ctrl+P",
                Action = _ =>
                {
                    ViewModel.TogglePin(item);
                    return false;
                }
            },
            new ContextMenuItem
            {
                Header = "Delete",
                Glyph = "\uE74D",
                InputGestureText = "Del",
                Action = _ =>
                {
                    ViewModel.DeleteItem(item);
                    return false;
                }
            }
        ];

        FontFamily? iconFontFamily = TryFindResource("MergedFluentIconsFontFamily") as FontFamily;
        ResultContextMenuHelper.PopulateItems(
            _entryContextMenu.Items,
            menuItems,
            static menuItem => _ = menuItem.ExecuteAsync(new ActionContext { ResultPosition = default }),
            iconFontFamily);

        if (_entryContextMenu.Items.Count == 0)
            return false;

        DpiScale dpi = VisualTreeHelper.GetDpi(this);

        if (openedViaKeyboard)
        {
            EntriesListBox.ScrollIntoView(item);
            ListBoxItem? container = EntriesListBox.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;
            if (container is null)
            {
                EntriesListBox.UpdateLayout();
                container = EntriesListBox.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;
            }

            if (container is null)
                return false;

            Point containerOrigin = container.PointToScreen(new Point(0, 0));
            Rect usableArea = TaskbarHelper.GetUsableMonitorBoundsPhysical(containerOrigin);
            _entryContextMenu.MaxHeight = usableArea.IsEmpty
                ? double.PositiveInfinity
                : Math.Max(100, usableArea.Height / dpi.DpiScaleY - 8);

            _entryContextMenu.PlacementTarget = container;
            _entryContextMenu.Placement = PlacementMode.Custom;
            _entryContextMenu.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
                ResultContextMenuHelper.PlaceCenteredInArea(popupSize, targetSize, containerOrigin, usableArea);
            _entryContextMenu.HorizontalOffset = 0;
            _entryContextMenu.VerticalOffset = 0;
        }
        else if (clickScreenPoint is { } screenPt)
        {
            Point listBoxOrigin = EntriesListBox.PointToScreen(new Point(0, 0));
            Rect usableArea = TaskbarHelper.GetUsableMonitorBoundsPhysical(screenPt);
            _entryContextMenu.MaxHeight = usableArea.IsEmpty
                ? double.PositiveInfinity
                : Math.Max(100, usableArea.Height / dpi.DpiScaleY - 8);

            Point desiredOffsetPhysical = new(screenPt.X - listBoxOrigin.X, screenPt.Y - listBoxOrigin.Y);

            _entryContextMenu.PlacementTarget = EntriesListBox;
            _entryContextMenu.Placement = PlacementMode.Custom;
            _entryContextMenu.CustomPopupPlacementCallback = (popupSize, _, _) =>
                ResultContextMenuHelper.PlaceClampedInArea(popupSize, listBoxOrigin, desiredOffsetPhysical, usableArea);
            _entryContextMenu.HorizontalOffset = 0;
            _entryContextMenu.VerticalOffset = 0;
        }
        else
        {
            return false;
        }

        SyncStationaryMousePosition();
        FlowNavigationHelper.SetOpenedViaKeyboard(_entryContextMenu, openedViaKeyboard);
        _isContextMenuOpen = true;
        _entryContextMenu.IsOpen = true;
        if (!_entryContextMenu.IsOpen)
            _isContextMenuOpen = false;

        return _isContextMenuOpen;
    }

    private void CloseEntryContextMenu()
    {
        if (_entryContextMenu.IsOpen)
            _entryContextMenu.IsOpen = false;
        _isContextMenuOpen = false;
    }

    private void ItemContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        _isContextMenuOpen = true;
    }

    private void ItemContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        SyncStationaryMousePosition();
        _isContextMenuOpen = false;
        _entryContextMenu.CustomPopupPlacementCallback = null;

        if (!IsVisible)
            return;

        if (!IsActive)
            HidePopup();
        else if (!IsInlinePreviewOpen)
            FocusSearchBox();
    }

    private static ClipboardPopupItemViewModel? FindPopupItemViewModel(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ListBoxItem { DataContext: ClipboardPopupItemViewModel item })
                return item;

            source = source is Visual or Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return null;
    }
}

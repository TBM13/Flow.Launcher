using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.Helper;
using Flow.Launcher.Interop;
using Flow.Launcher.Interop.Hardware;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.PluginSDK.UI;
using Flow.Launcher.ViewModel;
using DataObject = System.Windows.DataObject;
using Key = System.Windows.Input.Key;

namespace Flow.Launcher.Windows;

public partial class MainWindow : Window
{
    private readonly Logger<MainWindow> _logger;
    private readonly MainViewModel _vm;
    private readonly ISettingsAPI _settings;
    private readonly HotkeyManager _hotkeyManager;
    private readonly ILauncherAPI _launcher;
    private readonly IClipboardAPI _clipboard;
    private readonly Func<ActionContext> _createSelectedActionContext;
    private readonly Action _hideWindowAction;
    private readonly ContextMenu _resultContextMenu;
    private readonly ContextMenuTypeAhead _contextMenuTypeAhead = new();

    private HwndSource? _hwndSource;
    private int _initialWidth;
    private int _initialHeight;
    private bool _cloaked;

    private bool _isArrowKeyPressed = false;
    private bool _isSyncingQueryTextFromVm = false;
    private bool _taskbarShownByFlow = false;
    private bool _isResultContextMenuOpen = false;
    private bool _openedResultContextMenuViaKeyboard = false;
    private (int X, int Y)? _contextMenuKeyboardCursorPos;
    private CancellationTokenSource? _contextMenuLoadCts;
    private ContextMenuSession? _activeContextMenuSession;
    private double _lastDpiX;
    private double _lastDpiY;

    public MainWindow(
        Logger<MainWindow> logger,
        MainViewModel viewModel,
        ISettingsAPI settings,
        HotkeyManager hotkeyManager,
        ILauncherAPI launcher,
        IClipboardAPI clipboard)
    {
        _logger = logger;
        _vm = viewModel;
        _settings = settings;
        _hotkeyManager = hotkeyManager;
        _launcher = launcher;
        _clipboard = clipboard;
        _createSelectedActionContext = () => _vm.CreateActionContext(_vm.Results.SelectedItem!);
        _hideWindowAction = _vm.Hide;
        DataContext = _vm;

        InitializeComponent();

        _resultContextMenu = (ContextMenu)FindResource("ResultContextMenu");
        ResultListBox.IsContextMenuOpen = () => _isResultContextMenuOpen;

        BindCoreAppHotkeys();

        DataObject.AddPastingHandler(QueryTextBox, QueryTextBox_OnPaste);
    }

    private void BindCoreAppHotkeys()
    {
        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.OpenResultId,
            onTriggeredAsync: async () => await _vm.OpenResultAsync());

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.EscapeId,
            onTriggered: _vm.Esc);

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.TogglePreviewId,
            onTriggered: _vm.TogglePreview);

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.AutocompleteId,
            onTriggered: _vm.AutocompleteQuery);

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectNextResultId,
            onTriggered: () =>
            {
                _isArrowKeyPressed = true;
                ResultListBox.SyncStationaryMousePosition();
                _vm.Results.SelectNextResult();
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectPreviousResultId,
            onTriggered: () =>
            {
                _isArrowKeyPressed = true;
                ResultListBox.SyncStationaryMousePosition();
                _vm.Results.SelectPrevResult();
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectNextPageId,
            onTriggered: () =>
            {
                ResultListBox.SyncStationaryMousePosition();
                _vm.Results.SelectNextPage();
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectPreviousPageId,
            onTriggered: () =>
            {
                ResultListBox.SyncStationaryMousePosition();
                _vm.Results.SelectPrevPage();
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectFirstResultId,
            onTriggered: () =>
            {
                ResultListBox.SyncStationaryMousePosition();
                _vm.Results.SelectFirstResult();
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectLastResultId,
            onTriggered: () =>
            {
                ResultListBox.SyncStationaryMousePosition();
                _vm.Results.SelectLastResult();
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.ShowContextMenuId,
            onTriggeredAsync: () => OpenContextMenuAsync(
                _vm.Results.SelectedItem,
                clickScreenPoint: null,
                openedViaKeyboard: true),
            canExecute: () =>
            {
                if (_isResultContextMenuOpen)
                    return false;

                Hotkey assigned = _hotkeyManager.GetHotkeyInformation(DefaultHotkeys.ShowContextMenuId).Hotkey;
                if (assigned.Modifiers == ModifierKeys.None && assigned.MainKey == Key.Right)
                    return QueryTextBox.CaretIndex == QueryTextBox.Text.Length;

                return true;
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.ShowExtendedContextMenuId,
            onTriggeredAsync: () => OpenContextMenuAsync(
                _vm.Results.SelectedItem,
                clickScreenPoint: null,
                openedViaKeyboard: true,
                showExtended: true),
            canExecute: () =>
            {
                if (_isResultContextMenuOpen)
                    return false;

                Hotkey assigned = _hotkeyManager.GetHotkeyInformation(DefaultHotkeys.ShowExtendedContextMenuId).Hotkey;
                if (assigned.Modifiers == ModifierKeys.None && assigned.MainKey == Key.Right)
                    return QueryTextBox.CaretIndex == QueryTextBox.Text.Length;

                return true;
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.RequeryId,
            onTriggered: _vm.ReQuery);

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.CopyAlternativeId,
            onTriggered: _vm.CopyAlternative);

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.IncreaseWindowWidthId,
            onTriggered: _vm.IncreaseWidth);

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.DecreaseWindowWidthId,
            onTriggered: _vm.DecreaseWidth);

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.IncreaseMaxResultsId,
            onTriggered: _vm.IncreaseMaxResult);

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.DecreaseMaxResultsId,
            onTriggered: _vm.DecreaseMaxResult);
    }

    private void OnSourceInitialized(object sender, EventArgs e)
    {
        nint handle = WindowHelper.GetWindowHandle(this, true);
        _hwndSource = HwndSource.FromHwnd(handle);
        _hwndSource.AddHook(WndProc);
        WindowHelper.HideFromAltTab(handle);
        WindowHelper.DisableControlBox(handle);

        // Cloak window to prevent visual artifact at startup if it isn't meant to be visible yet
        if (!_vm.MainWindowVisibilityStatus)
        {
            WindowHelper.DWMSetCloakForWindow(handle, true);
            _cloaked = true;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _settings.PropertyChanged += (o, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(ISettingsAPI.HomeQueryPluginID):
                    if (string.IsNullOrEmpty(_vm.QueryText))
                    {
                        _vm.QueryResults();
                    }
                    break;
            }
        };

        // Reset preview
        _vm.ResetPreview();

        // Position window before it becomes visible
        _vm.BeforeShow += InitializePosition;
        _vm.CaretMoveToEndRequested += () => Dispatcher.Invoke(() => QueryTextBox.CaretIndex = QueryTextBox.Text.Length);
        _vm.SelectAllQueryRequested += () => Dispatcher.Invoke(QueryTextBox.SelectAll);

        // View model property changed event
        _vm.PropertyChanged += (o, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.MainWindowVisibilityStatus):
                    Dispatcher.Invoke(() =>
                    {
                        if (_vm.MainWindowVisibilityStatus)
                        {
                            if (_cloaked)
                            {
                                WindowHelper.DWMSetCloakForWindow(_hwndSource!.Handle, false);
                                _cloaked = false;
                            }

                            if (_settings.ShowTaskbarWhenOpened && !_taskbarShownByFlow)
                            {
                                TaskbarHelper.ShowTaskbar();
                                _taskbarShownByFlow = true;
                            }

                            Activate();

                            // Focus query box
                            QueryTextBox.Focus();
                        }
                        else
                        {
                            CloseResultContextMenu();

                            if (_taskbarShownByFlow)
                            {
                                TaskbarHelper.HideTaskbar();
                                _taskbarShownByFlow = false;
                            }
                        }
                    });
                    break;

                case nameof(MainViewModel.QueryText):
                    if (QueryTextBox.Text == _vm.QueryText)
                        return;

                    _isSyncingQueryTextFromVm = true;
                    try
                    {
                        // By using BeginChange and EndChange we allow CTRL + Z to undo this query
                        QueryTextBox.BeginChange();
                        QueryTextBox.Text = _vm.QueryText;
                        QueryTextBox.EndChange();
                    }
                    finally
                    {
                        _isSyncingQueryTextFromVm = false;
                    }
                    break;
            }
        };

        if (App.App.IsAutostart)
            _vm.Hide();
        else
            _vm.Show();

        // Initialize query state
        if (!string.IsNullOrEmpty(_settings.HomeQueryPluginID) && string.IsNullOrEmpty(_vm.QueryText))
        {
            _vm.QueryResults();
        }
    }

    private void OnClosed(object sender, EventArgs e)
    {
        CloseResultContextMenu();
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;

        Application.Current.Shutdown();
    }

    private void OnDeactivated(object sender, EventArgs e)
    {
        _isArrowKeyPressed = false;

        if (_isResultContextMenuOpen)
            return;

        // This condition stops extra hide call when animator is on,
        // which causes the toggling to occasional hide instead of show.
        if (_vm.MainWindowVisibilityStatus)
        {
            if (_settings.HideOnLostFocus)
            {
                _vm.Hide();
            }
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Special query-box path-segment backspace behavior
        if (key == Key.Back && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (QueryTextBox.Text.Length > 0
                && QueryTextBox.CaretIndex == QueryTextBox.Text.Length
                && (QueryTextBox.Text.Contains('\\') || QueryTextBox.Text.Contains('/')))
            {
                _vm.Backspace();
                e.Handled = true;
                return;
            }
        }

        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed || key.IsModifierKey())
            return;

        Hotkey pressed = new(key, Keyboard.Modifiers);
        ResultViewModel? selectedItem = _vm.Results.SelectedItem;

        if (_hotkeyManager.TryHandleKeyDown(
            pressed,
            selectedItem?.Result,
            selectedItem?.PluginID,
            _createSelectedActionContext,
            _hideWindowAction))
        {
            e.Handled = true;
        }
    }

    private void OnResultLeftClicked()
    {
        _ = _vm.OpenResultAsync();
    }

    private void OnResultRightClicked(ResultViewModel result, Point clickScreenPoint)
    {
        bool showExtended = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        _ = OpenContextMenuAsync(result, clickScreenPoint, openedViaKeyboard: false, showExtended: showExtended);
    }

    private async ValueTask OpenContextMenuAsync(
        ResultViewModel? target,
        Point? clickScreenPoint,
        bool openedViaKeyboard,
        bool showExtended = false)
    {
        if (target is null)
            return;

        ResultListBox.CloseActiveToolTip();
        ResultListBox.SyncStationaryMousePosition();

        CancelPendingContextMenuLoad();
        CancellationTokenSource cts = new();
        _contextMenuLoadCts = cts;

        ContextMenuSession? session = null;
        bool transferredOwnership = false;

        try
        {
            session = await _vm.GetContextMenuSessionAsync(
                target,
                clickScreenPoint,
                showExtended,
                cts.Token);

            if (cts.IsCancellationRequested
                || !_vm.MainWindowVisibilityStatus
                || !ReferenceEquals(_vm.Results.SelectedItem, target)
                || session.Items.Count == 0)
            {
                return;
            }

            DisposeActiveContextMenuSession();
            _activeContextMenuSession = session;
            transferredOwnership = true;

            FontFamily? iconFontFamily = TryFindResource("MergedFluentIconsFontFamily") as FontFamily;
            ResultContextMenuHelper.PopulateItems(
                _resultContextMenu.Items,
                session.Items,
                item => _ = _vm.ExecuteContextMenuItemAsync(item, target, clickScreenPoint),
                iconFontFamily,
                showExtended);

            if (_resultContextMenu.Items.Count == 0)
            {
                DisposeActiveContextMenuSession();
                return;
            }

            DpiScale dpi = VisualTreeHelper.GetDpi(this);

            if (openedViaKeyboard)
            {
                ListBoxItem? container = ResultListBox.GetContainerForItem(target);
                if (container is null)
                {
                    DisposeActiveContextMenuSession();
                    return;
                }

                Point containerOrigin = container.PointToScreen(new Point(0, 0));
                Rect usableArea = TaskbarHelper.GetUsableMonitorBoundsPhysical(containerOrigin);
                _resultContextMenu.MaxHeight = usableArea.IsEmpty
                    ? double.PositiveInfinity
                    : Math.Max(100, usableArea.Height / dpi.DpiScaleY - 8);

                _openedResultContextMenuViaKeyboard = true;
                _resultContextMenu.PlacementTarget = container;
                _resultContextMenu.Placement = PlacementMode.Custom;
                _resultContextMenu.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
                    ResultContextMenuHelper.PlaceCenteredInArea(popupSize, targetSize, containerOrigin, usableArea);
                _resultContextMenu.HorizontalOffset = 0;
                _resultContextMenu.VerticalOffset = 0;
            }
            else if (clickScreenPoint is { } screenPt)
            {
                Point listBoxOrigin = ResultListBox.PointToScreen(new Point(0, 0));
                Rect usableArea = TaskbarHelper.GetUsableMonitorBoundsPhysical(screenPt);
                _resultContextMenu.MaxHeight = usableArea.IsEmpty
                    ? double.PositiveInfinity
                    : Math.Max(100, usableArea.Height / dpi.DpiScaleY - 8);

                Point desiredOffsetPhysical = new(screenPt.X - listBoxOrigin.X, screenPt.Y - listBoxOrigin.Y);

                _openedResultContextMenuViaKeyboard = false;
                _resultContextMenu.PlacementTarget = ResultListBox;
                _resultContextMenu.Placement = PlacementMode.Custom;
                _resultContextMenu.CustomPopupPlacementCallback = (popupSize, _, _) =>
                    ResultContextMenuHelper.PlaceClampedInArea(popupSize, listBoxOrigin, desiredOffsetPhysical, usableArea);
                _resultContextMenu.HorizontalOffset = 0;
                _resultContextMenu.VerticalOffset = 0;
            }
            else
            {
                DisposeActiveContextMenuSession();
                return;
            }

            ResultListBox.CloseActiveToolTip();
            ResultListBox.SyncStationaryMousePosition();
            SetContextMenuKeyboardFocusMode(openedViaKeyboard);
            _isResultContextMenuOpen = true;
            _resultContextMenu.IsOpen = true;
            if (!_resultContextMenu.IsOpen)
            {
                _isResultContextMenuOpen = false;
                DisposeActiveContextMenuSession();
            }
        }
        finally
        {
            if (!transferredOwnership)
                session?.Dispose();

            if (ReferenceEquals(_contextMenuLoadCts, cts))
                _contextMenuLoadCts = null;
            cts.Dispose();
        }
    }

    private void DisposeActiveContextMenuSession()
    {
        if (_activeContextMenuSession is { } session)
        {
            _activeContextMenuSession = null;
            session.Dispose();
        }
    }

    private void CloseResultContextMenu()
    {
        CancelPendingContextMenuLoad();
        if (_resultContextMenu.IsOpen)
            _resultContextMenu.IsOpen = false;
        else
            DisposeActiveContextMenuSession();
        _isResultContextMenuOpen = false;
        _openedResultContextMenuViaKeyboard = false;
    }

    private void CancelPendingContextMenuLoad()
    {
        if (_contextMenuLoadCts is { } cts)
        {
            _contextMenuLoadCts = null;
            cts.Cancel();
        }
    }

    private void OnResultContextMenuOpened(object sender, RoutedEventArgs e)
    {
        _isResultContextMenuOpen = true;
        _contextMenuTypeAhead.Reset();

        if (_openedResultContextMenuViaKeyboard)
        {
            _openedResultContextMenuViaKeyboard = false;
            SetContextMenuKeyboardFocusMode(true);
            ResultContextMenuHelper.FocusFirstEnabledItem(_resultContextMenu);
        }
    }

    private void OnResultContextMenuPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is not (Key.None or Key.ImeProcessed or Key.DeadCharProcessed) && !key.IsModifierKey())
            SetContextMenuKeyboardFocusMode(true);

        if (key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Escape or Key.Return or Key.Tab or Key.Back)
            _contextMenuTypeAhead.Reset();

        // While mid-word in type-ahead (e.g. "open i"), prevent Space from triggering MenuItem actions
        if (key == Key.Space && _contextMenuTypeAhead.IsActive)
        {
            ItemsControl activeMenu = ResultContextMenuHelper.GetActiveMenu(_resultContextMenu);
            if (_contextMenuTypeAhead.HandleText(activeMenu, " ") is { } spaceMatch)
                spaceMatch.Focus();
            e.Handled = true;
            return;
        }

        ResultContextMenuHelper.HandlePreviewKeyDown(
            _resultContextMenu,
            e,
            id => _hotkeyManager.GetHotkeyInformation(id).Hotkey);
    }

    private void OnResultContextMenuPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]))
            return;

        // Space is already handled in PreviewKeyDown when mid-word; ignore standalone Space here
        if (e.Text == " ")
            return;

        SetContextMenuKeyboardFocusMode(true);

        ItemsControl activeMenu = ResultContextMenuHelper.GetActiveMenu(_resultContextMenu);
        if (_contextMenuTypeAhead.HandleText(activeMenu, e.Text) is { } match)
            match.Focus();

        e.Handled = true;
    }

    private void OnResultContextMenuPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!ResultContextMenuHelper.GetShowKeyboardFocusVisual(_resultContextMenu))
            return;

        if (WindowHelper.TryGetCursorPositionPhysical(out int x, out int y))
        {
            if (_contextMenuKeyboardCursorPos is { } prev && prev.X == x && prev.Y == y)
                return;
        }

        _contextMenuTypeAhead.Reset();
        SetContextMenuKeyboardFocusMode(false);
    }

    private void SetContextMenuKeyboardFocusMode(bool enabled)
    {
        ResultContextMenuHelper.SetShowKeyboardFocusVisual(_resultContextMenu, enabled);
        _contextMenuKeyboardCursorPos = enabled && WindowHelper.TryGetCursorPositionPhysical(out int x, out int y)
            ? (x, y)
            : null;
    }

    private void OnResultContextMenuClosed(object sender, RoutedEventArgs e)
    {
        ResultListBox.SyncStationaryMousePosition();
        _isResultContextMenuOpen = false;
        _openedResultContextMenuViaKeyboard = false;
        _contextMenuKeyboardCursorPos = null;
        _contextMenuTypeAhead.Reset();

        // Defer session disposal and menu cleanup past Normal/Input priority so any clicked MenuItem's
        // Click handler can still invoke its shell command before teardown.
        ContextMenuSession? closingSession = _activeContextMenuSession;
        _activeContextMenuSession = null;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            closingSession?.Dispose();
            if (!_resultContextMenu.IsOpen && _activeContextMenuSession is null)
            {
                _resultContextMenu.Items.Clear();
                _resultContextMenu.CustomPopupPlacementCallback = null;
                _resultContextMenu.PlacementTarget = null;
            }
        });

        if (!_vm.MainWindowVisibilityStatus)
            return;

        if (!IsActive)
        {
            if (_settings.HideOnLostFocus)
                _vm.Hide();
        }
        else
        {
            QueryTextBox.Focus();
        }
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (!_isArrowKeyPressed)
            return;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        Key nextKey = _hotkeyManager.GetHotkeyInformation(DefaultHotkeys.SelectNextResultId).Hotkey.MainKey;
        Key prevKey = _hotkeyManager.GetHotkeyInformation(DefaultHotkeys.SelectPreviousResultId).Hotkey.MainKey;

        if (key == nextKey || key == prevKey)
            _isArrowKeyPressed = false;
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_isArrowKeyPressed || _isResultContextMenuOpen)
        {
            e.Handled = true; // Ignore mouse hover while navigating via keyboard or while a context menu is open
        }
    }

    private void OnContextMenusForSettingsClick(object sender, RoutedEventArgs e)
    {
        _vm.Hide();
        _launcher.OpenSettings();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WindowHelper.WM_ENTERSIZEMOVE:
                _initialWidth = (int)Width;
                _initialHeight = (int)Height;
                handled = true;
                break;
            case WindowHelper.WM_EXITSIZEMOVE:
                //Prevent updating the number of results when the window height is below the height of a single result item.
                //This situation occurs not only when the user manually resizes the window, but also when the window is released from a side snap, as the OS automatically adjusts the window height.
                //(Without this check, releasing from a snap can cause the window height to hit the minimum, resulting in only 2 results being shown.)
                if (_initialHeight != (int)Height && Height > (QueryTextBox.Height + Const.ItemHeightSize))
                {
                    // Calculate max results to show
                    double itemCount = (Height - (QueryTextBox.Height + 14)) / Const.ItemHeightSize;
                    _settings.MaxResultsToShow = Math.Clamp(
                        (int)Math.Truncate(itemCount),
                        Const.MinResultsToShow,
                        Const.MaxResultsToShow);

                    SizeToContent = SizeToContent.Height;
                }
                else
                {
                    // Update height when exiting maximized snap state.
                    SizeToContent = SizeToContent.Height;
                }

                if (_initialWidth != (int)Width)
                {
                    _settings.WindowWidth = Width;
                    SizeToContent = SizeToContent.Height;
                }

                handled = true;
                break;
            case WindowHelper.WM_NCLBUTTONDBLCLK: // Block the double click in frame
                SizeToContent = SizeToContent.Height;
                handled = true;
                break;
            case WindowHelper.WM_SYSCOMMAND: // Block Maximize/Minimize by Win+Up and Win+Down Arrow
                var command = wParam.ToInt32() & 0xFFF0;
                if (command == WindowHelper.SC_MAXIMIZE || command == WindowHelper.SC_MINIMIZE)
                {
                    SizeToContent = SizeToContent.Height;
                    handled = true;
                }
                break;
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Avoid calling this function at startup since we can't access the monitor information while the user is logging-in.
    /// </summary>
    private void InitializePosition()
    {
        if (_settings.Display == DisplayType.RememberLastDisplay)
        {
            double previousWidth = _settings.LastDisplayWidth;
            double previousHeight = _settings.LastDisplayHeight;
            DpiScale currentDpi = VisualTreeHelper.GetDpi(this);
            double currentDpiX = currentDpi.PixelsPerInchX;
            double currentDpiY = currentDpi.PixelsPerInchY;
            double previousDpiX = _lastDpiX != 0 ? _lastDpiX : currentDpiX;
            double previousDpiY = _lastDpiY != 0 ? _lastDpiY : currentDpiY;

            double currentWidth = SystemParameters.VirtualScreenWidth;
            double currentHeight = SystemParameters.VirtualScreenHeight;

            if (previousWidth != 0 && previousHeight != 0 &&
                previousDpiX != 0 && previousDpiY != 0 &&
                (previousWidth != currentWidth ||
                 previousHeight != currentHeight ||
                 previousDpiX != currentDpiX || previousDpiY != currentDpiY))
            {
                (Left, Top) = WindowPositionCalculator.AdjustForResolutionChange(
                    Left,
                    Top,
                    previousWidth,
                    previousHeight,
                    SystemParameters.VirtualScreenLeft,
                    SystemParameters.VirtualScreenTop,
                    currentWidth,
                    currentHeight,
                    previousDpiX,
                    previousDpiY,
                    currentDpiX,
                    currentDpiY,
                    GetEffectiveWindowWidth(),
                    ActualHeight);
            }

            _settings.LastDisplayWidth = currentWidth;
            _settings.LastDisplayHeight = currentHeight;
            _lastDpiX = currentDpiX;
            _lastDpiY = currentDpiY;
        }
        else
        {
            MonitorInfo screen = SelectedScreen();
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            (Left, Top) = WindowPositionCalculator.CalculatePosition(
                _settings.DisplayPosition,
                screen.WorkingArea,
                dpi.DpiScaleX,
                dpi.DpiScaleY,
                GetEffectiveWindowWidth(),
                GetEffectiveQueryTextBoxHeight(),
                _settings.CustomDisplayPositionLeft,
                _settings.CustomDisplayPositionTop);
        }
    }

    /// <summary>
    /// Avoid calling this function at startup since we can't access the monitor information while the user is logging-in.
    /// </summary>
    private MonitorInfo SelectedScreen()
    {
        MonitorInfo? screen;
        switch (_settings.Display)
        {
            case DisplayType.Cursor:
                screen = MonitorHelper.GetCursorDisplayMonitor();
                break;
            case DisplayType.Focus:
                screen = MonitorHelper.GetNearestDisplayMonitor(WindowHelper.GetForegroundWindow());
                break;
            case DisplayType.Primary:
                screen = MonitorHelper.GetPrimaryDisplayMonitor();
                break;
            case DisplayType.Custom:
                var allScreens = MonitorHelper.GetDisplayMonitors();
                screen = allScreens.Count > 0
                    ? allScreens[Math.Clamp(_settings.DisplayNumber - 1, 0, allScreens.Count - 1)]
                    : null;
                break;
            default:
                screen = MonitorHelper.GetPrimaryDisplayMonitor();
                break;
        }

        return screen ?? MonitorHelper.GetPrimaryDisplayMonitor();
    }

    private double GetEffectiveWindowWidth()
    {
        if (ActualWidth > 0)
            return ActualWidth;

        double configuredWidth = !double.IsNaN(Width) && Width > 0 ? Width : _settings.WindowWidth;
        return Math.Max(MinWidth, configuredWidth);
    }

    private double GetEffectiveQueryTextBoxHeight()
    {
        if (QueryTextBox.ActualHeight > 0)
            return QueryTextBox.ActualHeight;

        return !double.IsNaN(QueryTextBox.Height) && QueryTextBox.Height > 0
            ? QueryTextBox.Height
            : 0;
    }

    private void QueryTextBox_OnCopy(object sender, ExecutedRoutedEventArgs e)
    {
        var result = _vm.Results.SelectedItem?.Result;
        if (QueryTextBox.SelectionLength == 0 && result != null)
        {
            if (result.CopyAction is not null)
            {
                result.CopyAction();
                return;
            }

            string copyText = result.CopyText;
            _clipboard.Copy(copyText, directCopy: true);
        }
        else if (!string.IsNullOrEmpty(QueryTextBox.Text))
        {
            _clipboard.Copy(QueryTextBox.SelectedText, showDefaultNotification: false);
        }
    }

    private void QueryTextBox_OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        try
        {
            if (e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText, true)
                && e.SourceDataObject.GetData(DataFormats.UnicodeText) is string text
                && text.AsSpan().ContainsAny('\r', '\n'))
            {
                // Normalize all Unix (\n), Mac (\r), and Windows (\r\n) line breaks to a single space
                string cleanText = text.Replace("\r\n", " ")
                    .Replace('\n', ' ')
                    .Replace('\r', ' ');

                DataObject data = new();
                data.SetData(DataFormats.UnicodeText, cleanText);
                e.DataObject = data;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Failed to sanitize pasted text");
        }
    }

    private void QueryTextBox_OnPreviewDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
    }

    private void OnQueryTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSyncingQueryTextFromVm)
            return;

        if (sender is TextBox tb)
        {
            _vm.QueryText = tb.Text;
            _vm.Query();
        }
    }
}

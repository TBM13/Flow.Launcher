using System.Windows;
using System.Windows.Controls;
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
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Logging;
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

    private HwndSource? _hwndSource;
    private int _initialWidth;
    private int _initialHeight;
    private bool _cloaked;

    private bool _isArrowKeyPressed = false;
    private bool _isSyncingQueryTextFromVm = false;
    private double _resultListboxVerticalOffset = 0;
    private double _lastDpiX;
    private double _lastDpiY;

    public MainWindow(
        Logger<MainWindow> logger,
        MainViewModel viewModel,
        ISettingsAPI settings,
        HotkeyManager hotkeyManager)
    {
        _logger = logger;
        _vm = viewModel;
        _settings = settings;
        _hotkeyManager = hotkeyManager;
        DataContext = _vm;

        InitializeComponent();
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
                _vm.SelectedResults.SelectNextResult();
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectPreviousResultId,
            onTriggered: () =>
            {
                _isArrowKeyPressed = true;
                _vm.SelectedResults.SelectPrevResult();
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectNextPageId,
            onTriggered: () => _vm.SelectedResults.SelectNextPage());

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectPreviousPageId,
            onTriggered: () => _vm.SelectedResults.SelectPrevPage());

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectFirstResultId,
            onTriggered: () => _vm.SelectedResults.SelectFirstResult());

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.SelectLastResultId,
            onTriggered: () => _vm.SelectedResults.SelectLastResult());

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.ShowContextMenuId,
            onTriggeredAsync: async () => await _vm.LoadContextMenuAsync(),
            canExecute: () =>
            {
                if (_vm.ContextMenuSelected)
                    return false;

                Hotkey assigned = _hotkeyManager.GetHotkeyInformation(DefaultHotkeys.ShowContextMenuId).Hotkey;
                if (assigned.Modifiers == ModifierKeys.None && assigned.MainKey == Key.Right)
                    return QueryTextBox.CaretIndex == QueryTextBox.Text.Length;

                return true;
            });

        _hotkeyManager.BindCoreAppHotkey(
            DefaultHotkeys.HideContextMenuId,
            onTriggered: _vm.Esc,
            canExecute: () =>
            {
                if (!_vm.ContextMenuSelected)
                    return false;

                Hotkey assigned = _hotkeyManager.GetHotkeyInformation(DefaultHotkeys.HideContextMenuId).Hotkey;
                if (assigned.Modifiers == ModifierKeys.None && assigned.MainKey == Key.Left)
                    return QueryTextBox.CaretIndex == 0;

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

    private void OnLoaded(object sender, RoutedEventArgs _)
    {
        _settings.PropertyChanged += (o, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(ISettingsAPI.ShowHomePage):
                    if (!_vm.ContextMenuSelected && string.IsNullOrEmpty(_vm.QueryText))
                    {
                        _vm.QueryResults();
                    }
                    break;
            }
        };

        // Reset preview
        _vm.ResetPreview();

        // Set the initial state of the QueryTextBoxCursorMovedToEnd property
        // Without this part, when shown for the first time, switching the context menu does not move the cursor to the end.
        _vm.QueryTextCursorMovedToEnd = false;

        // Position window before it becomes visible
        _vm.BeforeShow += InitializePosition;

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

                            Activate();

                            // Select last query if need
                            if (!_vm.LastQuerySelected)
                            {
                                QueryTextBox.SelectAll();
                                _vm.LastQuerySelected = true;
                            }

                            // Focus query box
                            QueryTextBox.Focus();
                        }
                    });
                    break;

                case nameof(MainViewModel.QueryTextCursorMovedToEnd):
                    if (_vm.QueryTextCursorMovedToEnd)
                    {
                        // QueryTextBox seems to be update with a DispatcherPriority as low as ContextIdle.
                        // To ensure QueryTextBox is up to date with QueryText from the View, we need to Dispatch with such a priority
                        Dispatcher.Invoke(() => QueryTextBox.CaretIndex = QueryTextBox.Text.Length);
                        _vm.QueryTextCursorMovedToEnd = false;
                    }
                    break;

                case nameof(MainViewModel.SelectedResults):
                    if (_vm.ContextMenuSelected && ResultListBox.ScrollViewer is { } svSave)
                    {
                        // Save current scroll position before switching to context menu
                        _resultListboxVerticalOffset = svSave.VerticalOffset;
                    }
                    break;

                case nameof(MainViewModel.LateSelectedResults):
                    if (!_vm.ContextMenuSelected && ResultListBox.ScrollViewer is { } svRestore)
                    {
                        // Restore previous scroll position after ResultsListBox rebinds to results
                        svRestore.ScrollToVerticalOffset(_resultListboxVerticalOffset);
                    }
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
        if (_settings.ShowHomePage && string.IsNullOrEmpty(_vm.QueryText))
        {
            _vm.QueryResults();
        }
    }

    private void OnClosed(object sender, EventArgs e)
    {
        try
        {
            _hwndSource?.RemoveHook(WndProc);
            _hwndSource?.Dispose();
        }
        catch (Exception)
        {
            // Ignored
        }
        finally
        {
            _hwndSource = null;
        }

        Application.Current.Shutdown();
    }

    private void OnDeactivated(object sender, EventArgs e)
    {
        _isArrowKeyPressed = false;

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
            if (!_vm.ContextMenuSelected
                && QueryTextBox.Text.Length > 0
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
        ResultViewModel? selectedItem = _vm.SelectedResults.SelectedItem;

        if (_hotkeyManager.TryHandleKeyDown(
            pressed,
            selectedItem?.Result,
            selectedItem?.PluginID,
            _vm.ContextMenuSelected,
            () => _vm.CreateActionContext(selectedItem!),
            _vm.Hide))
        {
            e.Handled = true;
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
        if (_isArrowKeyPressed)
        {
            e.Handled = true; // Ignore Mouse Hover when press Arrowkeys
        }
    }

    private void OnContextMenusForSettingsClick(object sender, RoutedEventArgs e)
    {
        _vm.Hide();
        IPublicAPI.Instance.OpenSettingDialog();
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
                    var shadowMargin = 0;

                    // Calculate max results to show
                    var itemCount = (Height - (QueryTextBox.Height + 14) - shadowMargin) / Const.ItemHeightSize;
                    if (itemCount < 2)
                    {
                        _settings.MaxResultsToShow = 2;
                    }
                    else
                    {
                        _settings.MaxResultsToShow = Convert.ToInt32(Math.Truncate(itemCount));
                    }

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
                AdjustPositionForResolutionChange(
                    previousWidth, previousHeight,
                    currentWidth, currentHeight,
                    previousDpiX, previousDpiY,
                    currentDpiX, currentDpiY);
            }

            _settings.LastDisplayWidth = currentWidth;
            _settings.LastDisplayHeight = currentHeight;
            _lastDpiX = currentDpiX;
            _lastDpiY = currentDpiY;
        }
        else
        {
            var screen = SelectedScreen();
            switch (_settings.DisplayPosition)
            {
                case DisplayPosition.Center:
                    Left = HorizonCenter(screen);
                    Top = VerticalCenter(screen);
                    break;
                case DisplayPosition.CenterTop:
                    Left = HorizonCenter(screen);
                    Top = VerticalTop(screen);
                    break;
                case DisplayPosition.LeftTop:
                    Left = HorizonLeft(screen);
                    Top = VerticalTop(screen);
                    break;
                case DisplayPosition.RightTop:
                    Left = HorizonRight(screen);
                    Top = VerticalTop(screen);
                    break;
                case DisplayPosition.Custom:
                    var customLeft = WpfHelper.TransformPixelsToDIP(this,
                        screen.WorkingArea.X + _settings.CustomDisplayPositionLeft, 0);
                    var customTop = WpfHelper.TransformPixelsToDIP(this, 0,
                        screen.WorkingArea.Y + _settings.CustomDisplayPositionTop);
                    Left = customLeft.X;
                    Top = customTop.Y;
                    break;
            }
        }
    }

    private void AdjustPositionForResolutionChange(
        double previousWidth, double previousHeight,
        double screenWidth, double screenHeight,
        double previousDpiX, double previousDpiY,
        double currentDpiX, double currentDpiY)
    {
        double widthRatio = screenWidth / previousWidth;
        double heightRatio = screenHeight / previousHeight;
        double dpiXRatio = currentDpiX / previousDpiX;
        double dpiYRatio = currentDpiY / previousDpiY;

        double newLeft = Left * widthRatio * dpiXRatio;
        double newTop = Top * heightRatio * dpiYRatio;

        double screenLeft = SystemParameters.VirtualScreenLeft;
        double screenTop = SystemParameters.VirtualScreenTop;

        double maxX = screenLeft + screenWidth - GetEffectiveWindowWidth();
        double maxY = screenTop + screenHeight - ActualHeight;

        Left = Math.Max(screenLeft, Math.Min(newLeft, maxX));
        Top = Math.Max(screenTop, Math.Min(newTop, maxY));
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

    private double HorizonCenter(MonitorInfo screen)
    {
        var dip1 = WpfHelper.TransformPixelsToDIP(this, screen.WorkingArea.X, 0);
        var dip2 = WpfHelper.TransformPixelsToDIP(this, screen.WorkingArea.Width, 0);
        var left = (dip2.X - GetEffectiveWindowWidth()) / 2 + dip1.X;
        return left;
    }

    private double VerticalCenter(MonitorInfo screen)
    {
        var dip1 = WpfHelper.TransformPixelsToDIP(this, 0, screen.WorkingArea.Y);
        var dip2 = WpfHelper.TransformPixelsToDIP(this, 0, screen.WorkingArea.Height);
        var top = (dip2.Y - GetEffectiveQueryTextBoxHeight()) / 4 + dip1.Y;
        return top;
    }

    private double HorizonRight(MonitorInfo screen)
    {
        var dip1 = WpfHelper.TransformPixelsToDIP(this, screen.WorkingArea.X, 0);
        var dip2 = WpfHelper.TransformPixelsToDIP(this, screen.WorkingArea.Width, 0);
        var left = (dip1.X + dip2.X - GetEffectiveWindowWidth()) - 10;
        return left;
    }

    private double HorizonLeft(MonitorInfo screen)
    {
        var dip1 = WpfHelper.TransformPixelsToDIP(this, screen.WorkingArea.X, 0);
        var left = dip1.X + 10;
        return left;
    }

    public double VerticalTop(MonitorInfo screen)
    {
        var dip1 = WpfHelper.TransformPixelsToDIP(this, 0, screen.WorkingArea.Y);
        var top = dip1.Y + 10;
        return top;
    }

    private void QueryTextBox_OnCopy(object sender, ExecutedRoutedEventArgs e)
    {
        var result = _vm.SelectedResults.SelectedItem?.Result;
        if (QueryTextBox.SelectionLength == 0 && result != null)
        {
            string copyText = result.CopyText;
            IPublicAPI.Instance.CopyToClipboard(copyText, directCopy: true);
        }
        else if (!string.IsNullOrEmpty(QueryTextBox.Text))
        {
            IPublicAPI.Instance.CopyToClipboard(QueryTextBox.SelectedText, showDefaultNotification: false);
        }
    }

    private void QueryTextBox_OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        try
        {
            if (e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText, true))
            {
                if (e.SourceDataObject.GetData(DataFormats.UnicodeText) is string text)
                {
                    // Normalize all Unix (\n), Mac (\r), and Windows (\r\n) line breaks to a single space
                    string cleanText = text.Replace("\r\n", " ")
                                        .Replace("\n", " ")
                                        .Replace("\r", " ");

                    DataObject data = new();
                    data.SetData(DataFormats.UnicodeText, cleanText);
                    e.DataObject = data;
                }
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

    private void QueryTextBox_TextChanged1(object sender, TextChangedEventArgs e)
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

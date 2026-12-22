using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Flow.Launcher.Interop;
using Flow.Launcher.Interop.Hardware;

namespace Flow.Launcher.Plugin.ColorPicker.UI;

public partial class ColorEditorWindow : Window
{
    private static readonly DependencyProperty ThemeProbeBrushProperty = DependencyProperty.Register(
        nameof(ThemeProbeBrush),
        typeof(Brush),
        typeof(ColorEditorWindow),
        new PropertyMetadata(null, static (d, _) => ((ColorEditorWindow)d).ApplyBackdrop()));

    private readonly Action _onPickRequested;
    private Slider? _draggingSlider;

    public ColorEditorViewModel ViewModel { get; }

    private Brush? ThemeProbeBrush
    {
        get => (Brush?)GetValue(ThemeProbeBrushProperty);
        set => SetValue(ThemeProbeBrushProperty, value);
    }

    public ColorEditorWindow(ColorEditorViewModel viewModel, Action onPickRequested)
    {
        ViewModel = viewModel;
        _onPickRequested = onPickRequested;
        DataContext = viewModel;
        InitializeComponent();
        WindowHelper.CloakUntilRendered(this);

        // React automatically whenever either Windows OS theme or Flow Launcher's theme changes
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
            WindowHelper.DisableControlBox(hwnd);
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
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
        bool isDark = ThemeHelper.IsDarkTheme(this);
        UpdateThemeResources(isDark);

        if (!WindowHelper.SupportsMica)
            return;

        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0)
            return;

        if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: not null } source)
            source.CompositionTarget.BackgroundColor = Colors.Transparent;

        WindowHelper.EnableWindowMica(hwnd, isDark);
    }

    private void UpdateThemeResources(bool isDark)
    {
        SolidColorBrush outerFill = new(isDark ? Color.FromRgb(0x45, 0x45, 0x45) : Colors.White);
        outerFill.Freeze();
        SolidColorBrush outerBorder = new(isDark ? Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x24, 0x00, 0x00, 0x00));
        outerBorder.Freeze();

        Resources["ThumbOuterFill"] = outerFill;
        Resources["ThumbOuterBorder"] = outerBorder;
    }

    public void PositionOnActiveMonitor()
    {
        MonitorInfo? monitor = null;
        try
        {
            monitor = MonitorHelper.GetCursorDisplayMonitor();
        }
        catch { }

        monitor ??= MonitorHelper.GetPrimaryDisplayMonitor();

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double physW = Width * scaleX;
        double physH = Height * scaleY;

        Rect work = monitor.WorkingArea;
        int x = (int)Math.Round(work.Left + ((work.Width - physW) * 0.5));
        int y = (int)Math.Round(work.Top + ((work.Height - physH) * 0.5));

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

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void PickButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelFineTune();
        _onPickRequested();
    }

    private void HistoryItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ColorHistoryItem item })
            ViewModel.SelectHistoryItem(item);
    }

    private void RemoveHistoryItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ColorHistoryItem item })
            ViewModel.RemoveHistoryItem(item);
    }

    private void PrevHistoryPage_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.PreviousHistoryPage();
    }

    private void NextHistoryPage_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.NextHistoryPage();
    }

    private void ShadeGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            ShadeGrid.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 4, 4);
        }
    }

    private void ShadeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ColorShadeItem shade })
            ViewModel.SelectShade(shade);
    }

    private void CopyFormatButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: ColorFormatItem item })
            ViewModel.CopyFormat(item);
    }

    private void FormatCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ColorFormatItem item })
            ViewModel.CopyFormat(item);
    }

    private void FineTuneBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ViewModel.CancelFineTune();
        e.Handled = true;
    }

    private void FineTuneCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void SelectFineTuneButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CommitFineTune();
    }

    private void ColorSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider slider
            || slider.Template?.FindName("PART_Track", slider) is not Track { Thumb: { } thumb } track)
        {
            return;
        }

        if (e.OriginalSource is DependencyObject source && IsDescendantOf(source, thumb))
            return;

        if (!UpdateSliderValueFromMouse(slider, track, e))
            return;

        e.Handled = true;
        slider.Focus();

        if (slider.CaptureMouse())
            _draggingSlider = slider;
    }

    private void ColorSlider_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!ReferenceEquals(_draggingSlider, sender) || sender is not Slider slider)
            return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _draggingSlider = null;
            slider.ReleaseMouseCapture();
            return;
        }

        if (slider.Template?.FindName("PART_Track", slider) is Track track)
        {
            UpdateSliderValueFromMouse(slider, track, e);
            e.Handled = true;
        }
    }

    private void ColorSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!ReferenceEquals(_draggingSlider, sender) || sender is not Slider slider)
            return;

        _draggingSlider = null;
        slider.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void ColorSlider_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (ReferenceEquals(_draggingSlider, sender))
            _draggingSlider = null;
    }

    private static bool UpdateSliderValueFromMouse(Slider slider, Track track, MouseEventArgs e)
    {
        if (track.ActualWidth <= 0 || slider.Maximum <= slider.Minimum)
            return false;

        double newValue = track.ValueFromPoint(e.GetPosition(track));
        if (double.IsNaN(newValue) || double.IsInfinity(newValue))
            return false;

        slider.Value = Math.Clamp(newValue, slider.Minimum, slider.Maximum);
        return true;
    }

    private static bool IsDescendantOf(DependencyObject element, DependencyObject ancestor)
    {
        DependencyObject? current = element;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
                return true;

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (ViewModel.IsFineTuneOpen)
                ViewModel.CancelFineTune();
            else
                Close();
        }
        else if (e.Key == Key.Enter && ViewModel.IsFineTuneOpen)
        {
            e.Handled = true;
            ViewModel.CommitFineTune();
        }
    }
}

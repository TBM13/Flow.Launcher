using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Flow.Launcher.Interop;
using Flow.Launcher.Interop.Hardware;
using Flow.Launcher.Plugin.ColorPicker.Core;

namespace Flow.Launcher.Plugin.ColorPicker.UI;

public partial class CursorPreviewWindow : Window
{
    private static readonly SolidColorBrush LightSwatchOutline = CreateFrozenBrush(90, 0, 0, 0);
    private static readonly SolidColorBrush DarkSwatchOutline = CreateFrozenBrush(70, 255, 255, 255);
    private static readonly SolidColorBrush DarkNameForeground = CreateFrozenBrush(0xCC, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush LightValueForeground = CreateFrozenBrush(0xFF, 0x1B, 0x1B, 0x1B);
    private static readonly SolidColorBrush LightNameForeground = CreateFrozenBrush(0xB8, 0x1B, 0x1B, 0x1B);
    private static readonly SolidColorBrush DarkFallbackBackground = CreateFrozenBrush(0xEC, 0x20, 0x20, 0x20);
    private static readonly SolidColorBrush LightFallbackBackground = CreateFrozenBrush(0xF2, 0xF9, 0xF9, 0xF9);
    private static readonly SolidColorBrush DarkFallbackBorder = CreateFrozenBrush(0x38, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush LightFallbackBorder = CreateFrozenBrush(0x28, 0x00, 0x00, 0x00);

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        SolidColorBrush brush = new(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly bool _useAcrylicBackdrop;
    private readonly SolidColorBrush _swatchBrush = new(Colors.Black);
    private nint _hwnd;
    private bool _isCloaked;
    private bool? _lastSwatchIsLight;
    private int _lastX = int.MinValue;
    private int _lastY = int.MinValue;

    public CursorPreviewWindow()
    {
        _useAcrylicBackdrop = WindowHelper.SupportsAcrylicPopup;
        if (!_useAcrylicBackdrop)
            AllowsTransparency = true;

        InitializeComponent();
        SwatchBorder.Background = _swatchBrush;
        ApplyTheme();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == 0)
            return;

        // Keep cloaked until positioned at the cursor so it never flashes at top-left
        try
        {
            WindowHelper.DWMSetCloakForWindow(_hwnd, true);
            _isCloaked = true;
        }
        catch { }

        WindowHelper.MakeClickThrough(_hwnd);
        WindowHelper.ExcludeFromCapture(_hwnd);
        ApplyBackdrop();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyBackdrop();
    }

    private void ApplyBackdrop()
    {
        if (!_useAcrylicBackdrop || _hwnd == 0)
            return;

        if (HwndSource.FromHwnd(_hwnd) is { CompositionTarget: not null } source)
            source.CompositionTarget.BackgroundColor = Colors.Transparent;

        WindowHelper.EnablePopupAcrylic(_hwnd, ThemeHelper.IsDarkTheme());
    }

    public void Reveal()
    {
        ApplyBackdrop();

        if (_isCloaked && _hwnd != 0)
        {
            _isCloaked = false;
            try
            {
                WindowHelper.DWMSetCloakForWindow(_hwnd, false);
            }
            catch { }
        }
    }

    public void ApplyTheme()
    {
        bool isDark = ThemeHelper.IsDarkTheme();
        if (isDark)
        {
            ColorValueText.Foreground = Brushes.White;
            ColorNameText.Foreground = DarkNameForeground;
        }
        else
        {
            ColorValueText.Foreground = LightValueForeground;
            ColorNameText.Foreground = LightNameForeground;
        }

        if (_useAcrylicBackdrop)
        {
            // Keep surface transparent so DWM Acrylic blur + tint shines through cleanly
            CardBorder.Background = Brushes.Transparent;
            CardBorder.BorderThickness = new Thickness(0);
            CardBorder.CornerRadius = new CornerRadius(0);
        }
        else
        {
            CardBorder.Background = isDark ? DarkFallbackBackground : LightFallbackBackground;
            CardBorder.BorderBrush = isDark ? DarkFallbackBorder : LightFallbackBorder;
            CardBorder.BorderThickness = new Thickness(1);
            CardBorder.CornerRadius = new CornerRadius(AllowsTransparency ? 8 : 0);
        }
    }

    public void UpdateColor(ColorModel color, string formattedValue, string? colorName)
    {
        _swatchBrush.Color = color.ToOpaqueMediaColor();

        bool isLight = color.IsLight;
        if (_lastSwatchIsLight != isLight)
        {
            _lastSwatchIsLight = isLight;
            SwatchBorder.BorderBrush = isLight ? LightSwatchOutline : DarkSwatchOutline;
        }

        ColorValueText.Text = formattedValue;

        if (!string.IsNullOrEmpty(colorName))
        {
            ColorNameText.Text = colorName;
            ColorNameText.Visibility = Visibility.Visible;
        }
        else
        {
            ColorNameText.Visibility = Visibility.Collapsed;
        }
    }

    public void PositionNearCursor(int cursorX, int cursorY, MonitorInfo? monitor, int extraOffsetPx = 0)
    {
        if (_hwnd == 0)
            return;

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double logicalW = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        double logicalH = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

        int physW = Math.Max(1, (int)Math.Ceiling(logicalW * scaleX));
        int physH = Math.Max(1, (int)Math.Ceiling(logicalH * scaleY));
        int offset = (int)Math.Round(16 * scaleX) + extraOffsetPx;

        int targetX = cursorX + offset;
        int targetY = cursorY + offset;

        if (monitor is not null)
        {
            Rect bounds = monitor.Bounds;
            if (targetX + physW > bounds.Right)
                targetX = cursorX - offset - physW;
            if (targetY + physH > bounds.Bottom)
                targetY = cursorY - offset - physH;

            targetX = (int)Math.Clamp(targetX, bounds.Left, Math.Max(bounds.Left, bounds.Right - physW));
            targetY = (int)Math.Clamp(targetY, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - physH));
        }

        if (targetX == _lastX && targetY == _lastY)
            return;

        _lastX = targetX;
        _lastY = targetY;
        WindowHelper.SetWindowPositionPhysical(_hwnd, targetX, targetY, topmost: true);
    }
}

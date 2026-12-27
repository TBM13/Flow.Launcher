using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Flow.Launcher.Interop;
using Flow.Launcher.Plugin.ColorPicker.Core;

namespace Flow.Launcher.Plugin.ColorPicker.UI;

public partial class MagnifierWindow : Window
{
    private const double ViewportSize = 152.0;

    private static readonly SolidColorBrush LightOuterReticleBrush = CreateFrozenBrush(0xEE, 0x00, 0x00, 0x00);
    private static readonly SolidColorBrush LightInnerReticleBrush = CreateFrozenBrush(0xCC, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush DarkOuterReticleBrush = CreateFrozenBrush(0xEE, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush DarkInnerReticleBrush = CreateFrozenBrush(0xCC, 0x00, 0x00, 0x00);
    private static readonly SolidColorBrush GridLineBrush = CreateFrozenBrush(0x30, 0x80, 0x80, 0x80);

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        SolidColorBrush brush = new(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private nint _hwnd;
    private bool _isCloaked;
    private WriteableBitmap? _bitmap;
    private int _bitmapSize;
    private int _lastZoomFactor = -1;
    private int _lastGridSampleSize;
    private bool? _lastCenterIsLight;
    private int _lastX = int.MinValue;
    private int _lastY = int.MinValue;

    public int PhysicalRadiusPx
    {
        get
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double scale = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            return (int)Math.Ceiling((ViewportSize * 0.5) * scale);
        }
    }

    public MagnifierWindow()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd != 0)
        {
            try
            {
                WindowHelper.DWMSetCloakForWindow(_hwnd, true);
                _isCloaked = true;
            }
            catch { }

            WindowHelper.MakeClickThrough(_hwnd);
            WindowHelper.ExcludeFromCapture(_hwnd);
        }
    }

    public void Reveal()
    {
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

    public void UpdateZoom(
        int cursorX,
        int cursorY,
        int zoomFactor,
        int sampleSize,
        byte[] bgraPixels,
        ColorModel centerColor)
    {
        if (_bitmap is null || _bitmapSize != sampleSize)
        {
            _bitmapSize = sampleSize;
            _bitmap = new WriteableBitmap(sampleSize, sampleSize, 96, 96, PixelFormats.Bgra32, null);
            ZoomImage.Source = _bitmap;
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, sampleSize, sampleSize), bgraPixels, sampleSize * 4, 0);

        if (_lastZoomFactor != zoomFactor)
        {
            _lastZoomFactor = zoomFactor;
            ZoomBadgeText.Text = $"{zoomFactor}x";
        }

        UpdateOverlayChrome(sampleSize, zoomFactor, centerColor);
        PositionCenteredOnCursor(cursorX, cursorY);
    }

    private void UpdateOverlayChrome(int sampleSize, int zoomFactor, ColorModel centerColor)
    {
        bool isLight = centerColor.IsLight;
        if (_lastCenterIsLight != isLight)
        {
            _lastCenterIsLight = isLight;
            if (isLight)
            {
                ReticleOuter.BorderBrush = LightOuterReticleBrush;
                ReticleInner.BorderBrush = LightInnerReticleBrush;
            }
            else
            {
                ReticleOuter.BorderBrush = DarkOuterReticleBrush;
                ReticleInner.BorderBrush = DarkInnerReticleBrush;
            }
        }

        if (_lastGridSampleSize == sampleSize)
            return;

        _lastGridSampleSize = sampleSize;
        double pixelDisplaySize = ViewportSize / sampleSize;
        double reticleSize = Math.Max(6.0, pixelDisplaySize + 2.0);
        ReticleOuter.Width = reticleSize;
        ReticleOuter.Height = reticleSize;

        GridCanvas.Children.Clear();

        if (zoomFactor < 4 || sampleSize > 45)
            return;

        SolidColorBrush gridBrush = GridLineBrush;

        for (int i = 1; i < sampleSize; i++)
        {
            double pos = i * pixelDisplaySize;

            GridCanvas.Children.Add(new Line
            {
                X1 = pos,
                Y1 = 0,
                X2 = pos,
                Y2 = ViewportSize,
                Stroke = gridBrush,
                StrokeThickness = 1
            });

            GridCanvas.Children.Add(new Line
            {
                X1 = 0,
                Y1 = pos,
                X2 = ViewportSize,
                Y2 = pos,
                Stroke = gridBrush,
                StrokeThickness = 1
            });
        }
    }

    private void PositionCenteredOnCursor(int cursorX, int cursorY)
    {
        if (_hwnd == 0)
            return;

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        int physW = (int)Math.Round(Width * scaleX);
        int physH = (int)Math.Round(Height * scaleY);
        int targetX = cursorX - (physW / 2);
        int targetY = cursorY - (physH / 2);

        if (targetX == _lastX && targetY == _lastY)
            return;

        _lastX = targetX;
        _lastY = targetY;
        WindowHelper.SetWindowPositionPhysical(_hwnd, targetX, targetY, topmost: true);
    }
}

using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Flow.Launcher.Interop;
using Flow.Launcher.Interop.Hardware;
using Flow.Launcher.Plugin.ColorPicker.Core;

namespace Flow.Launcher.Plugin.ColorPicker.UI;

public enum ColorPickOutcome
{
    Cancelled,
    CopyAndOpenEditor,
    CopyOnly
}

public readonly record struct ColorPickResult(ColorPickOutcome Outcome, ColorModel Color);

/// <summary>
/// Manages an active screen color-picking session with per-monitor capture overlays,
/// a floating cursor preview pill, and a scroll-wheel zoom magnifier.
/// </summary>
public sealed class ColorPickerSession : IDisposable
{
    private static readonly int[] ZoomLevels = [1, 2, 3, 4, 6, 8, 10, 12, 16];
    public const int WheelDeltaPerStep = 120;

    private readonly Settings _settings;
    private readonly Action<ColorPickResult> _onCompleted;
    private readonly ScreenColorSampler _sampler = new();
    private readonly List<ScreenCaptureOverlayWindow> _overlayWindows = [];
    private readonly CursorPreviewWindow _previewWindow = new();
    private readonly MagnifierWindow _magnifierWindow = new();
    private readonly DispatcherTimer _refreshTimer;

    private List<MonitorInfo> _monitors = [];
    private int _zoomIndex;
    private int _wheelDeltaAccumulator;
    private long _lastMoveSampleTicks;
    private int _lastSampledX = int.MinValue;
    private int _lastSampledY = int.MinValue;
    private int _lastSampledZoom = -1;
    private ColorModel? _lastRenderedColor;
    private byte[] _zoomBuffer = [];
    private ColorModel _currentColor;
    private ColorModel _pendingColor;
    private MouseButton? _pendingButton;
    private bool _completed;
    private bool _disposed;

    public bool IsActive => !_completed && !_disposed;

    public ColorPickerSession(Settings settings, Action<ColorPickResult> onCompleted)
    {
        _settings = settings;
        _onCompleted = onCompleted;

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(45)
        };
        _refreshTimer.Tick += (_, _) => SampleAtCurrentCursor();
    }

    public void Start()
    {
        if (_disposed || _completed)
            return;

        List<MonitorInfo> monitors;
        try
        {
            monitors = MonitorHelper.GetDisplayMonitors();
        }
        catch
        {
            monitors = [MonitorHelper.GetPrimaryDisplayMonitor()];
        }

        if (monitors.Count == 0)
            monitors.Add(MonitorHelper.GetPrimaryDisplayMonitor());

        _monitors = monitors;

        MonitorInfo? cursorMonitor = null;
        try
        {
            cursorMonitor = MonitorHelper.GetCursorDisplayMonitor();
        }
        catch { }

        bool anyActivated = false;
        foreach (MonitorInfo monitor in monitors)
        {
            bool shouldActivate = !anyActivated && (cursorMonitor is null || monitor.Bounds == cursorMonitor.Bounds);
            if (shouldActivate)
                anyActivated = true;

            ScreenCaptureOverlayWindow overlay = new(monitor.Bounds, shouldActivate);
            overlay.PreviewMouseMove += OnOverlayMouseMove;
            overlay.PreviewMouseDown += OnOverlayMouseDown;
            overlay.PreviewMouseUp += OnOverlayMouseUp;
            overlay.PreviewMouseWheel += OnOverlayMouseWheel;
            overlay.PreviewKeyDown += OnOverlayKeyDown;
            _overlayWindows.Add(overlay);
            overlay.Show();
        }

        // Populate and position preview window while cloaked, then reveal cleanly at the cursor
        _previewWindow.Show();
        SampleAtCurrentCursor();
        _previewWindow.UpdateLayout();
        SampleAtCurrentCursor();
        _previewWindow.Reveal();

        if (_overlayWindows.Count > 0)
        {
            ScreenCaptureOverlayWindow activeOverlay = _overlayWindows.FirstOrDefault(w => w.ShowActivated)
                ?? _overlayWindows[0];
            activeOverlay.Activate();
            activeOverlay.Focus();
        }

        _refreshTimer.Start();
    }

    public void Cancel()
    {
        Complete(new ColorPickResult(ColorPickOutcome.Cancelled, default));
    }

    private void OnOverlayMouseMove(object sender, MouseEventArgs e)
    {
        // Cap move-driven Acrylic SetWindowPos calls to ~60Hz to keep cursor movement lag-free
        long now = Environment.TickCount64;
        if (now - _lastMoveSampleTicks < 14)
            return;

        _lastMoveSampleTicks = now;
        SampleAtCurrentCursor();
    }

    private void OnOverlayMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_pendingButton is not null)
            return;

        if (e.ChangedButton is MouseButton.Left or MouseButton.Middle or MouseButton.Right)
        {
            SampleAtCurrentCursor();
            _pendingButton = e.ChangedButton;
            _pendingColor = _currentColor;
            if (sender is UIElement element)
                element.CaptureMouse();
        }
    }

    private void OnOverlayMouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is UIElement element && element.IsMouseCaptured)
            element.ReleaseMouseCapture();

        if (_pendingButton != e.ChangedButton)
            return;

        MouseButton button = e.ChangedButton;
        ColorModel picked = _pendingColor;
        _pendingButton = null;

        switch (button)
        {
            case MouseButton.Left:
                Complete(new ColorPickResult(ColorPickOutcome.CopyAndOpenEditor, picked));
                break;

            case MouseButton.Middle:
                Complete(new ColorPickResult(ColorPickOutcome.CopyOnly, picked));
                break;

            case MouseButton.Right:
                Complete(new ColorPickResult(ColorPickOutcome.Cancelled, default));
                break;
        }
    }

    private void OnOverlayMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        int steps = AccumulateWheelDelta(ref _wheelDeltaAccumulator, e.Delta);
        if (steps != 0)
            AdjustZoom(steps);
    }

    public static int AccumulateWheelDelta(ref int accumulator, int delta)
    {
        if (delta == 0)
            return 0;

        // Reset leftover momentum immediately when scroll direction reverses
        if ((accumulator > 0 && delta < 0) || (accumulator < 0 && delta > 0))
            accumulator = 0;

        accumulator += delta;
        int steps = accumulator / WheelDeltaPerStep;
        if (steps != 0)
            accumulator -= steps * WheelDeltaPerStep;

        return steps;
    }

    private void OnOverlayKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Cancel();
                break;

            case Key.Enter:
                e.Handled = true;
                SampleAtCurrentCursor();
                Complete(new ColorPickResult(ColorPickOutcome.CopyAndOpenEditor, _currentColor));
                break;

            case Key.Add or Key.OemPlus:
                e.Handled = true;
                AdjustZoom(1);
                break;

            case Key.Subtract or Key.OemMinus:
                e.Handled = true;
                AdjustZoom(-1);
                break;

            case Key.Left:
                e.Handled = true;
                NudgeCursor(-1, 0);
                break;

            case Key.Right:
                e.Handled = true;
                NudgeCursor(1, 0);
                break;

            case Key.Up:
                e.Handled = true;
                NudgeCursor(0, -1);
                break;

            case Key.Down:
                e.Handled = true;
                NudgeCursor(0, 1);
                break;
        }
    }

    private void AdjustZoom(int delta)
    {
        int nextIndex = Math.Clamp(_zoomIndex + delta, 0, ZoomLevels.Length - 1);
        if (nextIndex == _zoomIndex)
        {
            _wheelDeltaAccumulator = 0;
            return;
        }

        _zoomIndex = nextIndex;
        if (nextIndex == 0 || nextIndex == ZoomLevels.Length - 1)
            _wheelDeltaAccumulator = 0;

        bool revealMagnifier = false;
        if (ZoomLevels[_zoomIndex] > 1)
        {
            if (!_magnifierWindow.IsVisible)
            {
                _magnifierWindow.Show();
                revealMagnifier = true;
            }
        }
        else if (_magnifierWindow.IsVisible)
        {
            _magnifierWindow.Hide();
        }

        SampleAtCurrentCursor();
        if (revealMagnifier)
            _magnifierWindow.Reveal();
    }

    private void NudgeCursor(int dx, int dy)
    {
        var (x, y) = ScreenColorSampler.GetCursorPosition();
        ScreenColorSampler.SetCursorPosition(x + dx, y + dy);
        SampleAtCurrentCursor();
    }

    private void SampleAtCurrentCursor()
    {
        if (_completed || _disposed)
            return;

        var (cursorX, cursorY) = ScreenColorSampler.GetCursorPosition();
        int zoom = ZoomLevels[_zoomIndex];

        if (zoom > 1)
        {
            int sampleSize = GetOddSampleSize(zoom);
            int requiredBytes = sampleSize * sampleSize * 4;
            if (_zoomBuffer.Length < requiredBytes)
                _zoomBuffer = new byte[requiredBytes];

            if (_sampler.CaptureCenteredRegion(cursorX, cursorY, sampleSize, sampleSize, _zoomBuffer))
            {
                int centerOffset = ((sampleSize / 2) * sampleSize + (sampleSize / 2)) * 4;
                _currentColor = new ColorModel(
                    _zoomBuffer[centerOffset + 2],
                    _zoomBuffer[centerOffset + 1],
                    _zoomBuffer[centerOffset]);

                _magnifierWindow.UpdateZoom(cursorX, cursorY, zoom, sampleSize, _zoomBuffer, _currentColor);
            }
        }
        else
        {
            var (r, g, b) = _sampler.GetPixelColor(cursorX, cursorY);
            _currentColor = new ColorModel(r, g, b);
        }

        bool colorChanged = _lastRenderedColor is null || _lastRenderedColor.Value != _currentColor;
        bool positionOrZoomChanged = cursorX != _lastSampledX || cursorY != _lastSampledY || zoom != _lastSampledZoom;

        if (colorChanged)
        {
            _lastRenderedColor = _currentColor;
            string formatted = ColorFormatter.Format(_currentColor, _settings.DefaultCopyFormat, _settings.GetFormatOptions());
            string? colorName = _settings.ShowColorNameInPreview
                ? ColorNameHelper.GetNearestColorName(_currentColor)
                : null;

            _previewWindow.UpdateColor(_currentColor, formatted, colorName);
        }

        if (positionOrZoomChanged)
        {
            _lastSampledX = cursorX;
            _lastSampledY = cursorY;
            _lastSampledZoom = zoom;

            MonitorInfo? monitor = FindMonitorForPoint(cursorX, cursorY);
            int extraOffset = zoom > 1 ? _magnifierWindow.PhysicalRadiusPx + 6 : 0;
            _previewWindow.PositionNearCursor(cursorX, cursorY, monitor, extraOffset);
        }
    }

    private MonitorInfo? FindMonitorForPoint(int x, int y)
    {
        foreach (MonitorInfo monitor in _monitors)
        {
            if (x >= monitor.Bounds.Left && x < monitor.Bounds.Right
                && y >= monitor.Bounds.Top && y < monitor.Bounds.Bottom)
            {
                return monitor;
            }
        }

        return _monitors.Count > 0 ? _monitors[0] : null;
    }

    private static int GetOddSampleSize(int zoomFactor)
    {
        // Odd size ensures the exact pixel under the cursor sits squarely in the center of the loupe
        int raw = Math.Max(7, (int)Math.Round(152.0 / zoomFactor));
        return raw % 2 == 0 ? raw + 1 : raw;
    }

    private void Complete(ColorPickResult result)
    {
        if (_completed)
            return;

        _completed = true;
        CleanupWindows();
        _onCompleted(result);
    }

    private void CleanupWindows()
    {
        _refreshTimer.Stop();

        if (_magnifierWindow.IsVisible)
            _magnifierWindow.Hide();
        _magnifierWindow.Close();

        if (_previewWindow.IsVisible)
            _previewWindow.Hide();
        _previewWindow.Close();

        foreach (ScreenCaptureOverlayWindow overlay in _overlayWindows)
        {
            overlay.PreviewMouseMove -= OnOverlayMouseMove;
            overlay.PreviewMouseDown -= OnOverlayMouseDown;
            overlay.PreviewMouseUp -= OnOverlayMouseUp;
            overlay.PreviewMouseWheel -= OnOverlayMouseWheel;
            overlay.PreviewKeyDown -= OnOverlayKeyDown;
            overlay.Close();
        }

        _overlayWindows.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (!_completed)
        {
            _completed = true;
            CleanupWindows();
        }

        _sampler.Dispose();
    }
}

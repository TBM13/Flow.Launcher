using System.Windows.Input;
using System.Windows.Threading;
using PowerLauncher.Interop;
using PowerLauncher.Interop.Hardware;
using PowerLauncher.Plugin.ColorPicker.Core;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.Logging;

namespace PowerLauncher.Plugin.ColorPicker.UI;

public enum ColorPickOutcome
{
    Cancelled,
    CopyAndOpenEditor,
    CopyOnly
}

public readonly record struct ColorPickResult(ColorPickOutcome Outcome, ColorModel Color);

/// <summary>
/// Manages an active screen color-picking session using elevated global input capture via AdminHelper,
/// a non-activating floating cursor preview pill, and a scroll-wheel zoom magnifier
/// without altering the foreground window's focus.
/// </summary>
public sealed class ColorPickerSession : IDisposable
{
    private static readonly int[] ZoomLevels = [1, 2, 3, 4, 6, 8, 10, 12, 16];
    public const int WheelDeltaPerStep = 120;
    private const int MovePollIntervalMs = 14;
    private const int StationaryRefreshIntervalMs = 45;

    public static readonly Key[] BaseInterceptedKeys =
    [
        Key.Escape,
        Key.Enter,
        Key.Add,
        Key.OemPlus,
        Key.Subtract,
        Key.OemMinus
    ];

    public static readonly Key[] MagnifierInterceptedKeys =
    [
        .. BaseInterceptedKeys,
        Key.Left,
        Key.Right,
        Key.Up,
        Key.Down
    ];

    private readonly Settings _settings;
    private readonly IInputCaptureAPI _inputCapture;
    private readonly Action<ColorPickResult> _onCompleted;
    private readonly Logger? _logger;
    private readonly Dispatcher _dispatcher;
    private readonly ScreenColorSampler _sampler = new();
    private readonly DispatcherTimer _refreshTimer;

    private CursorPreviewWindow? _previewWindow;
    private MagnifierWindow? _magnifierWindow;
    private IInputCaptureSession? _captureSession;
    private List<MonitorInfo> _monitors = [];
    private int _zoomIndex;
    private int _wheelDeltaAccumulator;
    private long _lastSampleTicks;
    private int _lastSampledX = int.MinValue;
    private int _lastSampledY = int.MinValue;
    private int _lastSampledZoom = -1;
    private ColorModel? _lastRenderedColor;
    private byte[] _zoomBuffer = [];
    private ColorModel _currentColor;
    private ColorModel _pendingColor;
    private CapturedMouseButton? _pendingButton;
    private volatile bool _completed;
    private volatile bool _disposed;

    public bool IsActive => !_completed && !_disposed;
    private bool IsMagnifierVisible => ZoomLevels[_zoomIndex] > 1 && _magnifierWindow is { IsVisible: true };

    public ColorPickerSession(
        Settings settings,
        IInputCaptureAPI inputCapture,
        Action<ColorPickResult> onCompleted,
        Logger? logger = null)
    {
        _settings = settings;
        _inputCapture = inputCapture;
        _onCompleted = onCompleted;
        _logger = logger;
        _dispatcher = Dispatcher.CurrentDispatcher;

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Render, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(MovePollIntervalMs)
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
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

        try
        {
            _captureSession = _inputCapture.StartCapture(
                new InputCaptureOptions(CaptureMouse: true, InterceptedKeys: BaseInterceptedKeys),
                onMouseButton: OnCapturedMouseButton,
                onMouseWheel: OnCapturedMouseWheel,
                onKeyDown: OnCapturedKeyDown,
                onCancelled: OnCaptureCancelled);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, $"Failed to start color picker input capture");
            Cancel();
            return;
        }

        // Populate and position preview window while cloaked, then reveal cleanly at the cursor
        CursorPreviewWindow previewWindow = new();
        _previewWindow = previewWindow;
        previewWindow.Show();
        SampleAtCurrentCursor();
        previewWindow.UpdateLayout();
        SampleAtCurrentCursor();
        previewWindow.Reveal();

        _refreshTimer.Start();
    }

    public void Cancel()
    {
        Complete(new ColorPickResult(ColorPickOutcome.Cancelled, default));
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        if (_completed || _disposed)
            return;

        var (cursorX, cursorY) = ScreenColorSampler.GetCursorPosition();
        bool moved = cursorX != _lastSampledX || cursorY != _lastSampledY;

        // Track cursor smoothly (~60Hz) when moving, and re-sample stationary pixels every 45ms for animated content
        if (!moved && Environment.TickCount64 - _lastSampleTicks < StationaryRefreshIntervalMs)
            return;

        SampleAtPoint(cursorX, cursorY);
    }

    private void OnCapturedMouseButton(CapturedMouseButtonEvent e)
    {
        if (_completed || _disposed)
            return;

        if (e.IsDown)
            _dispatcher.BeginInvoke(DispatcherPriority.Input, () => HandleMouseDown(e.Button, e.X, e.Y));
        else
            _dispatcher.BeginInvoke(DispatcherPriority.Input, () => HandleMouseUp(e.Button));
    }

    private void OnCapturedMouseWheel(CapturedMouseWheelEvent e)
    {
        if (_completed || _disposed)
            return;

        _dispatcher.BeginInvoke(DispatcherPriority.Input, () => HandleMouseWheel(e.Delta));
    }

    private void OnCapturedKeyDown(CapturedKeyEvent e)
    {
        if (_completed || _disposed)
            return;

        _dispatcher.BeginInvoke(DispatcherPriority.Input, () => HandleKeyDown(e.Key));
    }

    private void OnCaptureCancelled()
    {
        if (_completed || _disposed)
            return;

        _dispatcher.BeginInvoke(DispatcherPriority.Input, Cancel);
    }

    private void HandleMouseDown(CapturedMouseButton button, int x, int y)
    {
        if (_completed || _disposed || _pendingButton is not null)
            return;

        SampleAtPoint(x, y);
        _pendingButton = button;
        _pendingColor = _currentColor;
    }

    private void HandleMouseUp(CapturedMouseButton button)
    {
        if (_completed || _disposed || _pendingButton != button)
            return;

        ColorModel picked = _pendingColor;
        _pendingButton = null;

        switch (button)
        {
            case CapturedMouseButton.Left:
                Complete(new ColorPickResult(ColorPickOutcome.CopyAndOpenEditor, picked));
                break;

            case CapturedMouseButton.Middle:
                Complete(new ColorPickResult(ColorPickOutcome.CopyOnly, picked));
                break;

            case CapturedMouseButton.Right:
                Complete(new ColorPickResult(ColorPickOutcome.Cancelled, default));
                break;
        }
    }

    private void HandleMouseWheel(int delta)
    {
        if (_completed || _disposed)
            return;

        int steps = AccumulateWheelDelta(ref _wheelDeltaAccumulator, delta);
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

    private void HandleKeyDown(Key key)
    {
        if (_completed || _disposed)
            return;

        switch (key)
        {
            case Key.Escape:
                Cancel();
                break;

            case Key.Enter:
                SampleAtCurrentCursor();
                Complete(new ColorPickResult(ColorPickOutcome.CopyAndOpenEditor, _currentColor));
                break;

            case Key.Add or Key.OemPlus:
                AdjustZoom(1);
                break;

            case Key.Subtract or Key.OemMinus:
                AdjustZoom(-1);
                break;

            case Key.Left:
                if (IsMagnifierVisible)
                    NudgeCursor(-1, 0);
                break;

            case Key.Right:
                if (IsMagnifierVisible)
                    NudgeCursor(1, 0);
                break;

            case Key.Up:
                if (IsMagnifierVisible)
                    NudgeCursor(0, -1);
                break;

            case Key.Down:
                if (IsMagnifierVisible)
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

        bool wasMagnifierVisible = ZoomLevels[_zoomIndex] > 1;
        _zoomIndex = nextIndex;
        if (nextIndex == 0 || nextIndex == ZoomLevels.Length - 1)
            _wheelDeltaAccumulator = 0;

        bool isMagnifierVisible = ZoomLevels[_zoomIndex] > 1;
        bool revealMagnifier = false;
        if (isMagnifierVisible)
        {
            _magnifierWindow ??= new MagnifierWindow();
            if (!_magnifierWindow.IsVisible)
            {
                _magnifierWindow.Show();
                revealMagnifier = true;
            }
        }
        else if (_magnifierWindow is { IsVisible: true })
        {
            _magnifierWindow.Hide();
        }

        if (isMagnifierVisible != wasMagnifierVisible)
        {
            _captureSession?.UpdateOptions(new InputCaptureOptions(
                CaptureMouse: true,
                InterceptedKeys: isMagnifierVisible ? MagnifierInterceptedKeys : BaseInterceptedKeys));
        }

        SampleAtCurrentCursor();
        if (revealMagnifier)
            _magnifierWindow?.Reveal();
    }

    private void NudgeCursor(int dx, int dy)
    {
        var (x, y) = ScreenColorSampler.GetCursorPosition();
        int targetX = x + dx;
        int targetY = y + dy;

        if (!ScreenColorSampler.SetCursorPosition(targetX, targetY)
            || ScreenColorSampler.GetCursorPosition() == (x, y))
        {
            // Elevated foreground windows block non-elevated SetCursorPos via UIPI; delegate to AdminHelper
            _inputCapture.MoveCursor(dx, dy);
            return;
        }

        SampleAtCurrentCursor();
    }

    private void SampleAtCurrentCursor()
    {
        if (_completed || _disposed)
            return;

        var (cursorX, cursorY) = ScreenColorSampler.GetCursorPosition();
        SampleAtPoint(cursorX, cursorY);
    }

    private void SampleAtPoint(int cursorX, int cursorY)
    {
        if (_completed || _disposed)
            return;

        _lastSampleTicks = Environment.TickCount64;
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

                _magnifierWindow?.UpdateZoom(cursorX, cursorY, zoom, sampleSize, _zoomBuffer, _currentColor);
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

            _previewWindow?.UpdateColor(_currentColor, formatted, colorName);
        }

        if (positionOrZoomChanged)
        {
            _lastSampledX = cursorX;
            _lastSampledY = cursorY;
            _lastSampledZoom = zoom;

            MonitorInfo? monitor = FindMonitorForPoint(cursorX, cursorY);
            int extraOffset = zoom > 1 && _magnifierWindow is not null
                ? _magnifierWindow.PhysicalRadiusPx + 6
                : 0;
            _previewWindow?.PositionNearCursor(cursorX, cursorY, monitor, extraOffset);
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
        CleanupSession();
        _onCompleted(result);
    }

    private void CleanupSession()
    {
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;

        IInputCaptureSession? captureSession = _captureSession;
        _captureSession = null;
        captureSession?.Dispose();

        if (_magnifierWindow is { } magnifier)
        {
            _magnifierWindow = null;
            if (magnifier.IsVisible)
                magnifier.Hide();
            magnifier.Close();
        }

        if (_previewWindow is { } preview)
        {
            _previewWindow = null;
            if (preview.IsVisible)
                preview.Hide();
            preview.Close();
        }

        _zoomBuffer = [];
        _sampler.Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (!_completed)
        {
            _completed = true;
            CleanupSession();
        }
    }
}

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PowerLauncher.PluginSDK.API;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace PowerLauncher.Interop.Input;

/// <summary>
/// Manages an on-demand low-level mouse hook (<c>WH_MOUSE_LL</c>) paired with an invisible,
/// non-activating topmost hit-test window so both physical mouse wheels and Windows Precision
/// Touchpad two-finger scrolling (which otherwise bypasses <c>WH_MOUSE_LL</c> over DirectManipulation
/// apps such as Explorer and Chromium/Electron) are intercepted without stealing focus.
/// </summary>
/// <remarks>Only one instance of this class can be active at a time.</remarks>
public sealed class MouseManager : IDisposable
{
    private const uint DmPointerHitTest = 0x0250;
    private const string CatcherWindowClassName = "PowerLauncherMouseCaptureCatcher";

    [Flags]
    private enum MouseButtonMask : byte
    {
        None = 0,
        Left = 1 << 0,
        Middle = 1 << 1,
        Right = 1 << 2
    }

    /// <summary>
    /// Invoked on left/middle/right button transitions. Return <see langword="true"/> on button-down
    /// to block both the press and its matching release. Invoked directly on the hook thread.
    /// </summary>
    public event Func<CapturedMouseButtonEvent, bool>? OnMouseButton;

    /// <summary>
    /// Invoked on vertical mouse wheel or precision touchpad scrolling. Return <see langword="true"/>
    /// to block the scroll event. Invoked directly on the hook thread.
    /// </summary>
    public event Func<CapturedMouseWheelEvent, bool>? OnMouseWheel;

    private static MouseManager? _activeInstance;
    private static int _windowClassCounter;

    // Serializes Start/Stop/Dispose transitions; never acquired by the hook thread so Join/Wait cannot deadlock
    private readonly Lock _lifecycleLock = new();
    private Thread? _hookThread;
    private uint _hookThreadId;
    private nint _catcherHwnd;
    private Exception? _threadInitException;
    private MouseButtonMask _suppressedButtons;
    private volatile bool _enabled;
    private volatile bool _disposed;

    public MouseManager()
    {
        if (Interlocked.CompareExchange(ref _activeInstance, this, null) is not null)
            throw new InvalidOperationException(
                $"Only one instance of {nameof(MouseManager)} can be active at a time");
    }

    internal nint CatcherWindowHandle => Volatile.Read(ref _catcherHwnd);

    /// <summary>
    /// Enables or disables global low-level mouse interception.
    /// When disabled, the hook is unhooked and its background thread exits immediately.
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        lock (_lifecycleLock)
        {
            if (enabled)
                StartHookLocked();
            else
                StopHookLocked();
        }
    }

    private void StartHookLocked()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_enabled)
            return;

        _enabled = true;
        _threadInitException = null;

        using ManualResetEventSlim initSignal = new(false);
        ManualResetEventSlim capturedSignal = initSignal;
        Thread hookThread = new(() => HookThreadProc(capturedSignal))
        {
            Name = "GlobalMouseHookThread",
            IsBackground = true
        };
        _hookThread = hookThread;

        hookThread.Start();
        initSignal.Wait();

        Exception? initException = _threadInitException;
        if (initException is not null)
        {
            _enabled = false;
            _hookThread = null;
            throw initException;
        }
    }

    private void StopHookLocked()
    {
        _enabled = false;
        uint threadId = Interlocked.Exchange(ref _hookThreadId, 0);
        Thread? threadToJoin = _hookThread;
        _hookThread = null;

        if (threadId != 0)
            PInvoke.PostThreadMessage(threadId, PInvoke.WM_QUIT, default, default);

        if (threadToJoin is not null && threadToJoin != Thread.CurrentThread)
        {
            try
            {
                threadToJoin.Join(500);
            }
            catch { }
        }
    }

    private unsafe void HookThreadProc(ManualResetEventSlim initSignal)
    {
        uint currentThreadId = PInvoke.GetCurrentThreadId();
        _suppressedButtons = MouseButtonMask.None;
        UnhookWindowsHookExSafeHandle? mouseHook = null;
        HMODULE moduleHandle = PInvoke.GetModuleHandle((PCWSTR)null);
        string? catcherClassName = null;
        ushort catcherClassAtom = 0;
        HWND catcherHwnd = HWND.Null;

        try
        {
            // Force message queue creation before signaling so StopHookLocked() can reliably post WM_QUIT
            _ = PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);
            Volatile.Write(ref _hookThreadId, currentThreadId);

            mouseHook = PInvoke.SetWindowsHookEx(
                WINDOWS_HOOK_ID.WH_MOUSE_LL, &StaticHookCallback, PInvoke.GetModuleHandle(null), 0);

            if (mouseHook.IsInvalid)
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            try
            {
                CreateScrollCatcherWindow(moduleHandle, out catcherClassName, out catcherClassAtom, out catcherHwnd);
            }
            catch
            {
                // Keep WH_MOUSE_LL working even if creating the DirectManipulation catcher window fails
                DestroyScrollCatcherWindow(moduleHandle, catcherClassName, catcherClassAtom, catcherHwnd);
                catcherClassName = null;
                catcherClassAtom = 0;
                catcherHwnd = HWND.Null;
                Volatile.Write(ref _catcherHwnd, 0);
            }
        }
        catch (Exception ex)
        {
            Interlocked.CompareExchange(ref _hookThreadId, 0, currentThreadId);
            Volatile.Write(ref _catcherHwnd, 0);
            DestroyScrollCatcherWindow(moduleHandle, catcherClassName, catcherClassAtom, catcherHwnd);
            mouseHook?.Dispose();
            _threadInitException = ex;
            return;
        }
        finally
        {
            initSignal.Set();
        }

        try
        {
            while (PInvoke.GetMessage(out MSG msg, HWND.Null, 0, 0).Value > 0)
            {
                PInvoke.TranslateMessage(in msg);
                PInvoke.DispatchMessage(in msg);
            }
        }
        finally
        {
            _suppressedButtons = MouseButtonMask.None;
            Interlocked.CompareExchange(ref _hookThreadId, 0, currentThreadId);
            Volatile.Write(ref _catcherHwnd, 0);
            DestroyScrollCatcherWindow(moduleHandle, catcherClassName, catcherClassAtom, catcherHwnd);
            mouseHook.Dispose();
        }
    }

    private unsafe void CreateScrollCatcherWindow(
        HMODULE moduleHandle,
        out string? className,
        out ushort classAtom,
        out HWND hwnd)
    {
        className = $"{CatcherWindowClassName}_{Interlocked.Increment(ref _windowClassCounter)}";
        classAtom = 0;
        hwnd = HWND.Null;

        fixed (char* classNamePtr = className)
        {
            WNDCLASSEXW wndClass = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &StaticWndProc,
                hInstance = (HINSTANCE)moduleHandle.Value,
                hCursor = PInvoke.LoadCursor(HINSTANCE.Null, PInvoke.IDC_ARROW),
                hbrBackground = new HBRUSH(PInvoke.GetStockObject(GET_STOCK_OBJECT_FLAGS.BLACK_BRUSH).Value),
                lpszClassName = classNamePtr
            };

            classAtom = PInvoke.RegisterClassEx(in wndClass);
            if (classAtom == 0)
                return;

            int x = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_XVIRTUALSCREEN);
            int y = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_YVIRTUALSCREEN);
            int width = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXVIRTUALSCREEN);
            int height = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYVIRTUALSCREEN);
            if (width <= 0 || height <= 0)
            {
                x = 0;
                y = 0;
                width = Math.Max(1, PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSCREEN));
                height = Math.Max(1, PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYSCREEN));
            }

            hwnd = PInvoke.CreateWindowEx(
                WINDOW_EX_STYLE.WS_EX_LAYERED
                    | WINDOW_EX_STYLE.WS_EX_NOACTIVATE
                    | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW
                    | WINDOW_EX_STYLE.WS_EX_TOPMOST,
                classNamePtr,
                null,
                WINDOW_STYLE.WS_POPUP,
                x,
                y,
                width,
                height,
                HWND.Null,
                HMENU.Null,
                (HINSTANCE)moduleHandle.Value,
                null);

            if (hwnd.IsNull)
            {
                DestroyScrollCatcherWindow(moduleHandle, className, classAtom, HWND.Null);
                className = null;
                classAtom = 0;
                return;
            }

            // Alpha=1/255 is visually imperceptible while staying hit-testable so Precision Touchpad
            // DM_POINTERHITTEST hits this window instead of DirectManipulation apps underneath.
            if (!PInvoke.SetLayeredWindowAttributes(hwnd, default, 1, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA))
            {
                DestroyScrollCatcherWindow(moduleHandle, className, classAtom, hwnd);
                className = null;
                classAtom = 0;
                hwnd = HWND.Null;
                return;
            }

            Volatile.Write(ref _catcherHwnd, (nint)hwnd.Value);
            _ = PInvoke.SetWindowDisplayAffinity(hwnd, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
            _ = PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        }
    }

    private static unsafe void DestroyScrollCatcherWindow(
        HMODULE moduleHandle,
        string? className,
        ushort classAtom,
        HWND hwnd)
    {
        if (!hwnd.IsNull && PInvoke.IsWindow(hwnd))
            PInvoke.DestroyWindow(hwnd);

        if (classAtom != 0 && !string.IsNullOrEmpty(className))
        {
            fixed (char* classNamePtr = className)
            {
                PInvoke.UnregisterClass(classNamePtr, (HINSTANCE)moduleHandle.Value);
            }
        }
    }

    private unsafe bool OwnsCatcherWindow(HWND hwnd) => (nint)hwnd.Value == Volatile.Read(ref _catcherHwnd);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT StaticWndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (Volatile.Read(ref _activeInstance) is { } instance && instance.OwnsCatcherWindow(hwnd))
        {
            try
            {
                return instance.CatcherWndProc(hwnd, msg, wParam, lParam);
            }
            catch
            {
                // Never let managed exceptions cross native WndProc boundary
            }
        }

        return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private LRESULT CatcherWndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_NCHITTEST:
                return new LRESULT((nint)PInvoke.HTCLIENT);

            case PInvoke.WM_MOUSEACTIVATE:
                return new LRESULT((nint)PInvoke.MA_NOACTIVATE);

            case DmPointerHitTest:
                // Reject DirectManipulation so Windows Precision Touchpad falls back to WM_MOUSEWHEEL
                // instead of scrolling Explorer / Chromium / WinUI windows underneath.
                return default;

            case PInvoke.WM_MOUSEWHEEL:
                if (_enabled && !_disposed)
                {
                    int delta = unchecked((short)(wParam.Value >> 16));
                    int x = unchecked((short)lParam.Value);
                    int y = unchecked((short)(lParam.Value >> 16));
                    if (delta != 0)
                        OnMouseWheel?.Invoke(new CapturedMouseWheelEvent(delta, x, y));
                }
                return default;

            case PInvoke.WM_MOUSEHWHEEL:
                // Swallow horizontal touchpad/wheel scrolling while mouse capture is active
                return default;

            default:
                return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static LRESULT StaticHookCallback(int nCode, WPARAM wParam, LPARAM lParam)
    {
        if (nCode >= 0 && Volatile.Read(ref _activeInstance) is { } instance)
        {
            try
            {
                return instance.HookCallback(nCode, wParam, lParam);
            }
            catch { }
        }

        return PInvoke.CallNextHookEx(default, nCode, wParam, lParam);
    }

    private LRESULT HookCallback(int nCode, WPARAM wParam, LPARAM lParam)
    {
        if (!_enabled || _disposed)
            return PInvoke.CallNextHookEx(default, nCode, wParam, lParam);

        uint msg = (uint)wParam.Value;
        switch (msg)
        {
            case PInvoke.WM_LBUTTONDOWN:
                return HandleMouseButton(CapturedMouseButton.Left, isDown: true, nCode, wParam, lParam);

            case PInvoke.WM_LBUTTONUP:
                return HandleMouseButton(CapturedMouseButton.Left, isDown: false, nCode, wParam, lParam);

            case PInvoke.WM_MBUTTONDOWN:
                return HandleMouseButton(CapturedMouseButton.Middle, isDown: true, nCode, wParam, lParam);

            case PInvoke.WM_MBUTTONUP:
                return HandleMouseButton(CapturedMouseButton.Middle, isDown: false, nCode, wParam, lParam);

            case PInvoke.WM_RBUTTONDOWN:
                return HandleMouseButton(CapturedMouseButton.Right, isDown: true, nCode, wParam, lParam);

            case PInvoke.WM_RBUTTONUP:
                return HandleMouseButton(CapturedMouseButton.Right, isDown: false, nCode, wParam, lParam);

            case PInvoke.WM_MOUSEWHEEL:
            {
                ReadMouseData(lParam, out int x, out int y, out uint mouseData);
                int delta = (short)(mouseData >> 16);
                if (OnMouseWheel?.Invoke(new CapturedMouseWheelEvent(delta, x, y)) == true)
                    return new LRESULT(1);

                return PInvoke.CallNextHookEx(default, nCode, wParam, lParam);
            }

            default:
                // Fast-path WM_MOUSEMOVE and other messages without touching lParam
                return PInvoke.CallNextHookEx(default, nCode, wParam, lParam);
        }
    }

    private LRESULT HandleMouseButton(
        CapturedMouseButton button,
        bool isDown,
        int nCode,
        WPARAM wParam,
        LPARAM lParam)
    {
        MouseButtonMask mask = ToMask(button);

        if (isDown)
        {
            ReadMouseData(lParam, out int x, out int y, out _);
            if (OnMouseButton?.Invoke(new CapturedMouseButtonEvent(button, IsDown: true, x, y)) == true)
            {
                _suppressedButtons |= mask;
                return new LRESULT(1);
            }

            return PInvoke.CallNextHookEx(default, nCode, wParam, lParam);
        }

        // Only swallow button-up for buttons whose press was suppressed so pre-existing holds release cleanly
        if ((_suppressedButtons & mask) != 0)
        {
            _suppressedButtons &= ~mask;
            ReadMouseData(lParam, out int x, out int y, out _);
            OnMouseButton?.Invoke(new CapturedMouseButtonEvent(button, IsDown: false, x, y));
            return new LRESULT(1);
        }

        return PInvoke.CallNextHookEx(default, nCode, wParam, lParam);
    }

    private static unsafe void ReadMouseData(LPARAM lParam, out int x, out int y, out uint mouseData)
    {
        MSLLHOOKSTRUCT* data = (MSLLHOOKSTRUCT*)lParam.Value;
        x = data->pt.X;
        y = data->pt.Y;
        mouseData = data->mouseData;
    }

    private static MouseButtonMask ToMask(CapturedMouseButton button) => button switch
    {
        CapturedMouseButton.Left => MouseButtonMask.Left,
        CapturedMouseButton.Middle => MouseButtonMask.Middle,
        CapturedMouseButton.Right => MouseButtonMask.Right,
        _ => MouseButtonMask.None
    };

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, true))
            return;

        lock (_lifecycleLock)
        {
            StopHookLocked();
        }

        Interlocked.CompareExchange(ref _activeInstance, null, this);
    }
}

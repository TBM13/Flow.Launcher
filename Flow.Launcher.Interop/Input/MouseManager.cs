using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Flow.Launcher.PluginSDK.API;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Flow.Launcher.Interop.Input;

/// <summary>
/// Manages an on-demand low-level mouse hook (<c>WH_MOUSE_LL</c>) to intercept mouse buttons and
/// vertical wheel events without keeping a hook or background thread alive when idle.
/// </summary>
/// <remarks>Only one instance of this class can be active at a time.</remarks>
public sealed class MouseManager : IDisposable
{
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
    /// Invoked on vertical mouse wheel scrolling. Return <see langword="true"/> to block the scroll event.
    /// Invoked directly on the hook thread.
    /// </summary>
    public event Func<CapturedMouseWheelEvent, bool>? OnMouseWheel;

    private static MouseManager? _activeInstance;

    // Serializes Start/Stop/Dispose transitions; never acquired by the hook thread so Join/Wait cannot deadlock
    private readonly Lock _lifecycleLock = new();
    private Thread? _hookThread;
    private uint _hookThreadId;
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

        try
        {
            // Force message queue creation before signaling so StopHookLocked() can reliably post WM_QUIT
            _ = PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);
            Volatile.Write(ref _hookThreadId, currentThreadId);

            mouseHook = PInvoke.SetWindowsHookEx(
                WINDOWS_HOOK_ID.WH_MOUSE_LL, &StaticHookCallback, PInvoke.GetModuleHandle(null), 0);

            if (mouseHook.IsInvalid)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        catch (Exception ex)
        {
            Interlocked.CompareExchange(ref _hookThreadId, 0, currentThreadId);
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
            mouseHook.Dispose();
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

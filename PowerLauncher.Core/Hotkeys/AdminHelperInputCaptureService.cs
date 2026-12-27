using PowerLauncher.AdminHelper.IPC;
using PowerLauncher.PluginSDK.API;

namespace PowerLauncher.Core.Hotkeys;

/// <summary>
/// Implements <see cref="IInputCaptureAPI"/> by delegating global mouse and keyboard capture
/// sessions to the elevated <see cref="AdminHelperClient"/>.
/// </summary>
public sealed class AdminHelperInputCaptureService : IInputCaptureAPI, IDisposable
{
    private readonly AdminHelperClient _client;
    private readonly Lock _lock = new();
    private volatile CaptureSession? _activeSession;
    private bool _disposed;

    public AdminHelperInputCaptureService(AdminHelperClient client)
    {
        _client = client;
        _client.OnCapturedMouseButton += HandleMouseButton;
        _client.OnCapturedMouseWheel += HandleMouseWheel;
        _client.OnCapturedKeyDown += HandleKeyDown;
        _client.OnDisconnected += HandleDisconnected;
    }

    public IInputCaptureSession StartCapture(
        InputCaptureOptions options,
        Action<CapturedMouseButtonEvent>? onMouseButton = null,
        Action<CapturedMouseWheelEvent>? onMouseWheel = null,
        Action<CapturedKeyEvent>? onKeyDown = null,
        Action? onCancelled = null)
    {
        CaptureSession session = new(this, onMouseButton, onMouseWheel, onKeyDown, onCancelled);

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // Detach any stale session before installing the new one so old callbacks cannot fire
            _activeSession?.Detach();
            _activeSession = session;

            try
            {
                _client.SetInputCapture(
                    enabled: true,
                    captureMouse: options.CaptureMouse,
                    captureKeys: options.InterceptedKeys);
            }
            catch
            {
                if (ReferenceEquals(_activeSession, session))
                    _activeSession = null;

                session.Detach();
                throw;
            }
        }

        return session;
    }

    public void MoveCursor(int dx, int dy)
    {
        if (dx == 0 && dy == 0)
            return;

        lock (_lock)
        {
            if (_disposed || !_client.IsConnected)
                return;

            try
            {
                _client.MoveCursor(dx, dy);
            }
            catch
            {
                // Pipe may already be closing during shutdown
            }
        }
    }

    private void UpdateCapture(CaptureSession session, InputCaptureOptions options)
    {
        lock (_lock)
        {
            if (_disposed || !ReferenceEquals(_activeSession, session) || !_client.IsConnected)
                return;

            try
            {
                _client.SetInputCapture(
                    enabled: true,
                    captureMouse: options.CaptureMouse,
                    captureKeys: options.InterceptedKeys);
            }
            catch
            {
                // Pipe may already be closing during shutdown
            }
        }
    }

    private void EndCapture(CaptureSession session)
    {
        lock (_lock)
        {
            session.Detach();
            if (!ReferenceEquals(_activeSession, session))
                return;

            _activeSession = null;
            if (!_disposed)
                TryStopHelperCaptureLocked();
        }
    }

    private void HandleDisconnected()
    {
        Action? cancelCallback;

        lock (_lock)
        {
            if (_activeSession is not { } session)
                return;

            _activeSession = null;
            cancelCallback = session.DetachAndTakeCancelCallback();
        }

        try
        {
            cancelCallback?.Invoke();
        }
        catch
        {
            // Never let subscriber exceptions escape onto the IPC reader thread
        }
    }

    private void TryStopHelperCaptureLocked()
    {
        if (!_client.IsConnected)
            return;

        try
        {
            _client.SetInputCapture(enabled: false);
        }
        catch
        {
            // Pipe may already be closing during shutdown
        }
    }

    private void HandleMouseButton(CapturedMouseButtonEvent e) => _activeSession?.InvokeMouseButton(e);
    private void HandleMouseWheel(CapturedMouseWheelEvent e) => _activeSession?.InvokeMouseWheel(e);
    private void HandleKeyDown(CapturedKeyEvent e) => _activeSession?.InvokeKeyDown(e);

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;
            bool hadActiveSession = _activeSession is not null;
            _activeSession?.Detach();
            _activeSession = null;

            if (hadActiveSession)
                TryStopHelperCaptureLocked();
        }

        _client.OnCapturedMouseButton -= HandleMouseButton;
        _client.OnCapturedMouseWheel -= HandleMouseWheel;
        _client.OnCapturedKeyDown -= HandleKeyDown;
        _client.OnDisconnected -= HandleDisconnected;
    }

    private sealed class CaptureSession(
        AdminHelperInputCaptureService owner,
        Action<CapturedMouseButtonEvent>? onMouseButton,
        Action<CapturedMouseWheelEvent>? onMouseWheel,
        Action<CapturedKeyEvent>? onKeyDown,
        Action? onCancelled) : IInputCaptureSession
    {
        private volatile Action<CapturedMouseButtonEvent>? _onMouseButton = onMouseButton;
        private volatile Action<CapturedMouseWheelEvent>? _onMouseWheel = onMouseWheel;
        private volatile Action<CapturedKeyEvent>? _onKeyDown = onKeyDown;
        private volatile Action? _onCancelled = onCancelled;
        private int _disposed;

        public void InvokeMouseButton(CapturedMouseButtonEvent e)
        {
            try { _onMouseButton?.Invoke(e); } catch { }
        }

        public void InvokeMouseWheel(CapturedMouseWheelEvent e)
        {
            try { _onMouseWheel?.Invoke(e); } catch { }
        }

        public void InvokeKeyDown(CapturedKeyEvent e)
        {
            try { _onKeyDown?.Invoke(e); } catch { }
        }

        public void Detach()
        {
            _onMouseButton = null;
            _onMouseWheel = null;
            _onKeyDown = null;
            _onCancelled = null;
        }

        public Action? DetachAndTakeCancelCallback()
        {
            Action? cancel = _onCancelled;
            Detach();
            return cancel;
        }

        public void UpdateOptions(InputCaptureOptions options)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            owner.UpdateCapture(this, options);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            owner.EndCapture(this);
        }
    }
}

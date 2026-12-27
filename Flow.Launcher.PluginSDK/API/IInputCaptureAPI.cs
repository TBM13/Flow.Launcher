using System.Windows.Input;

namespace Flow.Launcher.PluginSDK.API;

public enum CapturedMouseButton
{
    Left,
    Middle,
    Right
}

public readonly record struct CapturedMouseButtonEvent(CapturedMouseButton Button, bool IsDown, int X, int Y);

public readonly record struct CapturedMouseWheelEvent(int Delta, int X, int Y);

public readonly record struct CapturedKeyEvent(Key Key, ModifierKeys Modifiers);

/// <summary>
/// Options controlling what global input events are intercepted during an input capture session.
/// </summary>
public readonly record struct InputCaptureOptions(
    bool CaptureMouse = true,
    IReadOnlyCollection<Key>? InterceptedKeys = null);

/// <summary>
/// Starts temporary global mouse and keyboard input capture sessions without changing window focus.
/// </summary>
public interface IInputCaptureAPI
{
    /// <summary>
    /// Starts a global input capture session. Disposing the returned handle stops capture
    /// and clears all callback references.
    /// </summary>
    IDisposable StartCapture(
        InputCaptureOptions options,
        Action<CapturedMouseButtonEvent>? onMouseButton = null,
        Action<CapturedMouseWheelEvent>? onMouseWheel = null,
        Action<CapturedKeyEvent>? onKeyDown = null,
        Action? onCancelled = null);

    /// <summary>
    /// Moves the cursor by the specified physical pixel delta via the elevated helper,
    /// allowing cursor nudging even when an elevated window has foreground focus.
    /// </summary>
    void MoveCursor(int dx, int dy);
}

using System.Windows.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace PowerLauncher.Interop;

/// <summary>
/// Listens for system clipboard changes using a lightweight Win32 message-only window.
/// Must be constructed and disposed on a thread with an active message pump (e.g. WPF UI thread).
/// </summary>
public sealed class ClipboardMonitor : IDisposable
{
    private static readonly nint HwndMessage = new(-3);
    private const int WmClipboardUpdate = (int)PInvoke.WM_CLIPBOARDUPDATE;

    private HwndSource? _hwndSource;
    private bool _listenerRegistered;
    private bool _disposed;

    /// <summary>
    /// Raised on the owner thread whenever Windows reports a clipboard update (<c>WM_CLIPBOARDUPDATE</c>).
    /// </summary>
    public event Action? ClipboardUpdated;

    public ClipboardMonitor()
    {
        HwndSourceParameters parameters = new("PowerLauncherClipboardMonitor")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0,
            ParentWindow = HwndMessage
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
        _listenerRegistered = PInvoke.AddClipboardFormatListener(new HWND(_hwndSource.Handle));
    }

    /// <summary>
    /// Whether the underlying Win32 clipboard format listener was registered successfully.
    /// </summary>
    public bool IsListening => _listenerRegistered && !_disposed;

    /// <summary>
    /// Retrieves the current system clipboard sequence number.
    /// </summary>
    public static uint GetSequenceNumber() => PInvoke.GetClipboardSequenceNumber();

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmClipboardUpdate && !_disposed)
            ClipboardUpdated?.Invoke();

        return 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        if (_hwndSource is not null)
        {
            if (_listenerRegistered)
            {
                _ = PInvoke.RemoveClipboardFormatListener(new HWND(_hwndSource.Handle));
                _listenerRegistered = false;
            }

            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}

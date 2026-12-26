namespace Flow.Launcher.Plugin.ClipboardHistory.Core;

/// <summary>
/// Platform abstraction for reading/writing system clipboard data and simulating paste.
/// </summary>
public interface IClipboardPlatformService
{
    uint GetClipboardSequenceNumber();
    uint LastWrittenSequenceNumber { get; }
    Task<ClipboardEntry?> ReadCurrentClipboardAsync(CancellationToken cancellationToken = default);
    Task<bool> WriteEntryAsync(ClipboardEntry entry, CancellationToken cancellationToken = default);
    nint GetForegroundWindow();
    Task PasteToWindowAsync(nint targetForegroundHwnd, bool waitForMainWindowHide = false, Func<bool>? isMainWindowVisible = null);
}

namespace PowerLauncher.PluginSDK.API;

/// <summary>
/// Interacts with the system clipboard, including copying content and simulating paste.
/// </summary>
public interface IClipboardAPI
{
    /// <summary>
    /// Copies <paramref name="text"/> to the clipboard.
    /// When <paramref name="directCopy"/> is <see langword="true"/> and <paramref name="text"/> is an existing
    /// file or directory path, copies that file or directory as a file drop list instead of plain text.
    /// </summary>
    /// <param name="text">Text or file/directory path to copy.</param>
    /// <param name="directCopy">When <see langword="true"/>, copies existing file/folder paths as file drop entries.</param>
    /// <param name="showDefaultNotification">Whether to display a toast notification on success.</param>
    void Copy(string text, bool directCopy = false, bool showDefaultNotification = true);

    /// <summary>
    /// Simulates a Ctrl+V paste keystroke into the current foreground window via the elevated helper,
    /// allowing pasting into elevated windows that would otherwise block non-elevated input via UIPI.
    /// </summary>
    void SimulatePaste();
}

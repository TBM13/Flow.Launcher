using System.Collections.Specialized;
using System.IO;
using System.Windows;
using Flow.Launcher.AdminHelper.IPC;
using Flow.Launcher.Interop.Input;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Logging;

namespace Flow.Launcher.Services;

/// <summary>
/// Implements <see cref="IClipboardAPI"/> with retry handling for transient clipboard locks
/// and elevated paste simulation via <see cref="AdminHelperClient"/>.
/// </summary>
public sealed class ClipboardService(
    Logger<ClipboardService> logger,
    INotificationAPI notifications,
    AdminHelperClient adminHelperClient) : IClipboardAPI
{
    public void Copy(string text, bool directCopy = false, bool showDefaultNotification = true)
    {
        if (string.IsNullOrEmpty(text))
            return;

        _ = CopyAsync(text, directCopy, showDefaultNotification);
    }

    public void SimulatePaste()
    {
        if (adminHelperClient.IsConnected)
        {
            try
            {
                adminHelperClient.SimulatePaste();
                return;
            }
            catch (Exception ex)
            {
                logger.LogDebug($"Failed to delegate paste to AdminHelper, falling back to local SendInput: {ex.Message}");
            }
        }

        KeyboardManager.SimulatePaste();
    }

    private async Task CopyAsync(string text, bool directCopy, bool showDefaultNotification)
    {
        try
        {
            bool copyAsFileDrop = false;
            bool isFile = false;

            if (directCopy)
            {
                (isFile, bool isDir) = await Task.Run(() =>
                {
                    bool fileExists = File.Exists(text);
                    return (fileExists, !fileExists && Directory.Exists(text));
                }).ConfigureAwait(false);
                copyAsFileDrop = isFile || isDir;
            }

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted)
                return;

            // Sometimes the clipboard is locked and cannot be accessed; retry a few times before giving up
            const int maxRetries = 6;
            int delayMs = copyAsFileDrop ? 50 : 100;
            StringCollection? paths = copyAsFileDrop ? [text] : null;

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                if (dispatcher.HasShutdownStarted)
                    return;

                bool succeeded = await dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        if (paths is not null)
                            Clipboard.SetFileDropList(paths);
                        else
                            Clipboard.SetText(text);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, $"Failed to copy {(paths is not null ? "file/folder" : "text")} to clipboard, retries left: {maxRetries - attempt}");
                        return false;
                    }
                });

                if (succeeded)
                {
                    if (showDefaultNotification)
                    {
                        if (paths is not null)
                            notifications.Show($"Copy {(isFile ? "File" : "Folder")}", "Completed successfully");
                        else
                            notifications.Show("Copy Text", "Completed successfully");
                    }
                    return;
                }

                if (attempt < maxRetries)
                    await Task.Delay(delayMs).ConfigureAwait(false);
            }

            notifications.ShowError("Failed to copy");
        }
        catch (TaskCanceledException)
        {
            // Application dispatcher is shutting down
        }
        catch (Exception ex)
        {
            logger.LogError(ex, $"Unexpected error while copying to clipboard");
        }
    }
}

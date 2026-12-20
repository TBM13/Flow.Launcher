using System.ComponentModel;
using System.Diagnostics;
using Flow.Launcher.Interop;
using Flow.Launcher.Interop.Programs;
using Flow.Launcher.Interop.Services;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Plugin.ProcessKiller;

internal sealed record ProcessInfo(int Pid, string ProcessName, string Path, string? WindowTitle, bool AnyWindowVisible);

internal static class ProcessUtils
{
    private const long SnapshotCacheTtlMs = 500;
    private static readonly Lock SnapshotLock = new();
    private static List<ProcessInfo>? _cachedSnapshot;
    private static long _cachedSnapshotTick;
    private static bool _cachedShowTitle;
    private static bool _cachedPutVisibleTop;
    private static bool _cachedFilterSvchost;

    public static void InvalidateCache()
    {
        lock (SnapshotLock)
        {
            _cachedSnapshot = null;
            _cachedSnapshotTick = 0;
        }
    }

    public static List<ProcessInfo>? GetKillableProcesses(Settings.Settings settings, Logger logger, bool forceRefresh = false)
    {
        bool needWindows = settings.ShowWindowTitle || settings.PutVisibleWindowProcessesTop;
        long now = Environment.TickCount64;

        if (!forceRefresh)
        {
            lock (SnapshotLock)
            {
                if (_cachedSnapshot is not null
                    && now - _cachedSnapshotTick < SnapshotCacheTtlMs
                    && _cachedShowTitle == settings.ShowWindowTitle
                    && _cachedPutVisibleTop == settings.PutVisibleWindowProcessesTop
                    && _cachedFilterSvchost == settings.FilterSvchostProcesses)
                {
                    return _cachedSnapshot;
                }
            }
        }

        // Get all non-system processes and immediately dispose all Process handles
        Process[] allProcesses = Process.GetProcesses();
        if (allProcesses.Length == 0)
            return null;

        List<ProcessInfo> killableProcesses = new(allProcesses.Length);
        var processWindowData = needWindows ? GetWindowsInfo() : [];

        foreach (Process p in allProcesses)
        {
            using (p)
            {
                int pid = p.Id;
                // Filter system processes
                if (pid is 0 or 4)
                    continue;

                string path = TryGetProcessFileName(pid, p.ProcessName, logger);
                if (string.IsNullOrEmpty(path))
                    // Processes without a file path are usually system processes
                    continue;

                // Skip svchost.exe services
                if (settings.FilterSvchostProcesses
                    && path.Equals(ServiceHelper.SvchostPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                string? windowTitle = null;
                bool anyWindowVisible = false;
                if (processWindowData.TryGetValue(pid, out var data))
                {
                    windowTitle = data.VisibleTitle ?? data.HiddenTitle;
                    anyWindowVisible = data.IsVisible;
                }

                killableProcesses.Add(new(pid, p.ProcessName, path, windowTitle, anyWindowVisible));
            }
        }

        lock (SnapshotLock)
        {
            _cachedSnapshot = killableProcesses;
            _cachedSnapshotTick = Environment.TickCount64;
            _cachedShowTitle = settings.ShowWindowTitle;
            _cachedPutVisibleTop = settings.PutVisibleWindowProcessesTop;
            _cachedFilterSvchost = settings.FilterSvchostProcesses;
        }

        return killableProcesses;
    }

    /// <summary>
    /// Retrieves the first visible (or hidden fallback) window title per process and whether at least one window is visible.
    /// </summary>
    private static Dictionary<int, (string? VisibleTitle, string? HiddenTitle, bool IsVisible)> GetWindowsInfo()
    {
        List<nint> windowHandles = WindowHelper.GetAllWindows();

        Dictionary<int, (string? VisibleTitle, string? HiddenTitle, bool IsVisible)> result = [];
        foreach (nint hwnd in windowHandles)
        {
            try
            {
                WindowHelper.GetWindowThreadProcessId(hwnd, out uint processId);
                int pid = (int)processId;
                if (pid == 0)
                    continue;

                bool isVisible = WindowHelper.IsWindowVisible(hwnd);
                result.TryGetValue(pid, out var data);

                if (isVisible)
                    data.IsVisible = true;

                // Only fetch window title if we still need one for this visibility class
                bool needTitle = isVisible
                    ? data.VisibleTitle is null
                    : (data.VisibleTitle is null && data.HiddenTitle is null);

                if (needTitle)
                {
                    string title = WindowHelper.GetWindowTitle(hwnd);
                    if (!string.IsNullOrWhiteSpace(title))
                    {
                        if (isVisible)
                            data.VisibleTitle = title;
                        else
                            data.HiddenTitle = title;
                    }
                }

                result[pid] = data;
            }
            catch
            {
                // Window may close or become inaccessible mid-enumeration
            }
        }

        return result;
    }

    /// <summary>
    /// Returns all processes whose path match the given one.
    /// </summary>
    public static List<(int Pid, string ProcessName)> GetProcessesWithPath(string processPath, Logger logger)
    {
        Process[] allProcesses = Process.GetProcesses();
        List<(int Pid, string ProcessName)> matches = [];

        foreach (Process p in allProcesses)
        {
            using (p)
            {
                int pid = p.Id;
                if (pid is 0 or 4)
                    continue;

                string path = TryGetProcessFileName(pid, p.ProcessName, logger);
                if (path.Equals(processPath, StringComparison.OrdinalIgnoreCase))
                    matches.Add((pid, p.ProcessName));
            }
        }

        return matches;
    }

    public static void TryKill(int pid, string processName, PluginInitContext context)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            if (!p.HasExited)
            {
                p.Kill();
                p.WaitForExit(50);
            }
        }
        catch (ArgumentException)
        {
            // Process already exited
        }
        catch (Exception e)
        {
            context.Logger.LogError(e, $"Failed to kill process {processName} ({pid})");
            context.Notifications.ShowError($"Failed to kill {processName} ({pid}): {e.Message}");
        }
    }

    private static string TryGetProcessFileName(int pid, string processName, Logger logger)
    {
        try
        {
            return ProcessHelper.GetProcessFileName((uint)pid);
        }
        catch (Exception e)
        {
            // It is common to get access denied errors
            if (e is not Win32Exception win32Ex || win32Ex.NativeErrorCode != 5)
                logger.LogError(e, $"Failed to get file name for process {processName} ({pid})");

            return string.Empty;
        }
    }
}

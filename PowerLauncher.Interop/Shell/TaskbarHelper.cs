using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace PowerLauncher.Interop.Shell;

/// <summary>
/// Helper class for interacting with the Windows taskbar.
/// </summary>
public static class TaskbarHelper
{
    private const string TaskbarClassName = "Shell_TrayWnd";
    private const string SecondaryTaskbarClassName = "Shell_SecondaryTrayWnd";
    private const uint TrayBarFlag = 0x05D1;    // Magic from https://github.com/Oliviaophia/SmartTaskbar
    private const double AutoHideEdgeThresholdPx = 8.0;

    /// <summary>
    /// Shows the taskbar.
    /// </summary>
    /// <exception cref="Win32Exception"></exception>
    public static unsafe void ShowTaskbar()
    {
        // Find the taskbar window
        HWND taskbarHwnd = PInvoke.FindWindowEx(HWND.Null, HWND.Null, TaskbarClassName);
        if (taskbarHwnd == HWND.Null)
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        HMONITOR mon = PInvoke.MonitorFromWindow(taskbarHwnd, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        if (!PInvoke.PostMessage(taskbarHwnd, TrayBarFlag, new WPARAM(1), new LPARAM((nint)mon.Value)))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    /// <summary>
    /// Hides the taskbar.
    /// </summary>
    /// <exception cref="Win32Exception"></exception>
    public static void HideTaskbar()
    {
        // Find the taskbar window
        HWND taskbarHwnd = PInvoke.FindWindowEx(HWND.Null, HWND.Null, TaskbarClassName);
        if (taskbarHwnd == HWND.Null)
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        if (!PInvoke.PostMessage(taskbarHwnd, TrayBarFlag, default, default))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    /// <summary>
    /// Returns the usable screen work area (in physical pixels) for the monitor containing
    /// <paramref name="physicalPoint"/>, subtracting any currently visible auto-hide taskbar
    /// (which Windows promotes into a higher Z-order band without shrinking <c>rcWork</c>).
    /// </summary>
    public static unsafe Rect GetUsableMonitorBoundsPhysical(Point physicalPoint)
    {
        System.Drawing.Point pt = new((int)Math.Round(physicalPoint.X), (int)Math.Round(physicalPoint.Y));
        HMONITOR monitor = PInvoke.MonitorFromPoint(pt, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);

        MONITORINFO info = new() { cbSize = (uint)sizeof(MONITORINFO) };
        if (!PInvoke.GetMonitorInfo(monitor, ref info))
            return Rect.Empty;

        Rect workArea = new(
            new Point(info.rcWork.left, info.rcWork.top),
            new Point(info.rcWork.right, info.rcWork.bottom));

        workArea = SubtractVisibleTaskbarWindow(workArea, TaskbarClassName);
        workArea = SubtractVisibleTaskbarWindow(workArea, SecondaryTaskbarClassName);
        return workArea;
    }

    private static unsafe Rect SubtractVisibleTaskbarWindow(Rect workArea, string className)
    {
        HWND hwnd = HWND.Null;
        while (true)
        {
            hwnd = PInvoke.FindWindowEx(HWND.Null, hwnd, className);
            if (hwnd.IsNull)
                break;

            if (!PInvoke.IsWindowVisible(hwnd))
                continue;

            if (!PInvoke.GetWindowRect(hwnd, out RECT rect))
                continue;

            Rect taskbarRect = new(new Point(rect.left, rect.top), new Point(rect.right, rect.bottom));
            workArea = SubtractTaskbarFromWorkArea(workArea, taskbarRect);
        }

        return workArea;
    }

    internal static Rect SubtractTaskbarFromWorkArea(Rect workArea, Rect taskbarRect)
    {
        if (workArea.IsEmpty || taskbarRect.IsEmpty)
            return workArea;

        Rect overlap = Rect.Intersect(workArea, taskbarRect);
        if (overlap.IsEmpty)
            return workArea;

        // Horizontal taskbar (top or bottom edge)
        if (overlap.Width >= workArea.Width * 0.5
            && overlap.Height > AutoHideEdgeThresholdPx
            && overlap.Height < workArea.Height * 0.5)
        {
            double midY = workArea.Top + workArea.Height / 2;
            if (overlap.Top >= midY)
            {
                double newHeight = Math.Max(0, overlap.Top - workArea.Top);
                return new Rect(workArea.Left, workArea.Top, workArea.Width, newHeight);
            }

            if (overlap.Bottom <= midY)
            {
                double newTop = overlap.Bottom;
                double newHeight = Math.Max(0, workArea.Bottom - newTop);
                return new Rect(workArea.Left, newTop, workArea.Width, newHeight);
            }
        }

        // Vertical taskbar (left or right edge)
        if (overlap.Height >= workArea.Height * 0.5
            && overlap.Width > AutoHideEdgeThresholdPx
            && overlap.Width < workArea.Width * 0.5)
        {
            double midX = workArea.Left + workArea.Width / 2;
            if (overlap.Left >= midX)
            {
                double newWidth = Math.Max(0, overlap.Left - workArea.Left);
                return new Rect(workArea.Left, workArea.Top, newWidth, workArea.Height);
            }

            if (overlap.Right <= midX)
            {
                double newLeft = overlap.Right;
                double newWidth = Math.Max(0, workArea.Right - newLeft);
                return new Rect(newLeft, workArea.Top, newWidth, workArea.Height);
            }
        }

        return workArea;
    }
}

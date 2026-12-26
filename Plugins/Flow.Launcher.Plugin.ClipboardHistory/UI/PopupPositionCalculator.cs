using System.Windows;

namespace Flow.Launcher.Plugin.ClipboardHistory.UI;

public static class PopupPositionCalculator
{
    private const int ScreenEdgeMargin = 8;

    /// <summary>
    /// Computes the physical top-left window coordinates near the cursor while keeping the popup
    /// fully inside the monitor's working area.
    /// </summary>
    public static (int X, int Y) CalculatePhysicalPosition(
        int cursorX,
        int cursorY,
        int popupWidthPhysical,
        int popupHeightPhysical,
        Rect monitorWorkingAreaPhysical)
    {
        double minX = monitorWorkingAreaPhysical.Left + ScreenEdgeMargin;
        double maxX = monitorWorkingAreaPhysical.Right - popupWidthPhysical - ScreenEdgeMargin;
        double minY = monitorWorkingAreaPhysical.Top + ScreenEdgeMargin;
        double maxY = monitorWorkingAreaPhysical.Bottom - popupHeightPhysical - ScreenEdgeMargin;

        int x = maxX < minX
            ? (int)Math.Round(monitorWorkingAreaPhysical.Left)
            : (int)Math.Round(Math.Clamp(cursorX, minX, maxX));

        int y = maxY < minY
            ? (int)Math.Round(monitorWorkingAreaPhysical.Top)
            : (int)Math.Round(Math.Clamp(cursorY, minY, maxY));

        return (x, y);
    }
}

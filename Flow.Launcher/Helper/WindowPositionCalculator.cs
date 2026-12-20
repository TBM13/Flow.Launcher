using System.Windows;
using Flow.Launcher.Core.Settings;

namespace Flow.Launcher.Helper;

/// <summary>
/// Pure coordinate and DPI math for positioning <see cref="Windows.MainWindow"/>.
/// </summary>
internal static class WindowPositionCalculator
{
    private const double EdgePadding = 10;

    public static (double Left, double Top) PixelsToDip(
        double pixelX,
        double pixelY,
        double dpiScaleX,
        double dpiScaleY)
    {
        double safeScaleX = dpiScaleX > 0 ? dpiScaleX : 1.0;
        double safeScaleY = dpiScaleY > 0 ? dpiScaleY : 1.0;
        return ((int)(pixelX / safeScaleX), (int)(pixelY / safeScaleY));
    }

    public static (double Left, double Top) CalculatePosition(
        DisplayPosition position,
        Rect workingAreaPx,
        double dpiScaleX,
        double dpiScaleY,
        double windowWidthDip,
        double queryBoxHeightDip,
        double customLeftPx = 0,
        double customTopPx = 0)
    {
        (double areaLeft, double areaTop) = PixelsToDip(workingAreaPx.X, workingAreaPx.Y, dpiScaleX, dpiScaleY);
        (double areaWidth, double areaHeight) = PixelsToDip(workingAreaPx.Width, workingAreaPx.Height, dpiScaleX, dpiScaleY);

        double centerX = (areaWidth - windowWidthDip) / 2 + areaLeft;
        double leftX = areaLeft + EdgePadding;
        double rightX = areaLeft + areaWidth - windowWidthDip - EdgePadding;
        double centerY = (areaHeight - queryBoxHeightDip) / 4 + areaTop;
        double topY = areaTop + EdgePadding;

        return position switch
        {
            DisplayPosition.Center => (centerX, centerY),
            DisplayPosition.CenterTop => (centerX, topY),
            DisplayPosition.LeftTop => (leftX, topY),
            DisplayPosition.RightTop => (rightX, topY),
            DisplayPosition.Custom => PixelsToDip(
                workingAreaPx.X + customLeftPx,
                workingAreaPx.Y + customTopPx,
                dpiScaleX,
                dpiScaleY),
            _ => (centerX, centerY)
        };
    }

    public static (double Left, double Top) AdjustForResolutionChange(
        double currentLeft,
        double currentTop,
        double previousWidth,
        double previousHeight,
        double screenLeft,
        double screenTop,
        double screenWidth,
        double screenHeight,
        double previousDpiX,
        double previousDpiY,
        double currentDpiX,
        double currentDpiY,
        double windowWidthDip,
        double windowHeightDip)
    {
        double widthRatio = screenWidth / previousWidth;
        double heightRatio = screenHeight / previousHeight;
        double dpiXRatio = currentDpiX / previousDpiX;
        double dpiYRatio = currentDpiY / previousDpiY;

        double newLeft = currentLeft * widthRatio * dpiXRatio;
        double newTop = currentTop * heightRatio * dpiYRatio;

        double maxX = screenLeft + screenWidth - windowWidthDip;
        double maxY = screenTop + screenHeight - windowHeightDip;

        return (
            Math.Max(screenLeft, Math.Min(newLeft, maxX)),
            Math.Max(screenTop, Math.Min(newTop, maxY)));
    }
}

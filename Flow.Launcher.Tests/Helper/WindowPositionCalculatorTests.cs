using System.Windows;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.Helper;

namespace Flow.Launcher.Tests.Helper;

public class WindowPositionCalculatorTests
{
    [Fact]
    public void CalculatePosition_Center_CentersWindowProperlyAt100PercentDpi()
    {
        Rect screen = new(0, 0, 1920, 1080);

        var (left, top) = WindowPositionCalculator.CalculatePosition(
            DisplayPosition.Center,
            screen,
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            windowWidthDip: 800,
            queryBoxHeightDip: 42);

        // Center of 1920 with 800px window -> left edge at 560, not 960
        Assert.Equal(560, left);
        Assert.Equal((1080 - 42) / 4.0, top);
    }

    [Fact]
    public void CalculatePosition_Center_RespectsHighDpiAndNegativeMonitorOrigin()
    {
        // Secondary monitor to the left at 150% DPI: physical [-1920, 0, 1920, 1080] -> DIP [-1280, 0, 1280, 720]
        Rect screen = new(-1920, 0, 1920, 1080);

        var (left, top) = WindowPositionCalculator.CalculatePosition(
            DisplayPosition.Center,
            screen,
            dpiScaleX: 1.5,
            dpiScaleY: 1.5,
            windowWidthDip: 780,
            queryBoxHeightDip: 42);

        Assert.Equal((1280 - 780) / 2.0 - 1280, left);
        Assert.Equal((720 - 42) / 4.0, top);
    }

    [Theory]
    [InlineData(DisplayPosition.CenterTop, 560, 10)]
    [InlineData(DisplayPosition.LeftTop, 10, 10)]
    [InlineData(DisplayPosition.RightTop, 1110, 10)]
    public void CalculatePosition_CornersAndTopEdges_ReturnExpectedDipCoordinates(
        DisplayPosition position,
        double expectedLeft,
        double expectedTop)
    {
        Rect screen = new(0, 0, 1920, 1080);

        var (left, top) = WindowPositionCalculator.CalculatePosition(
            position,
            screen,
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            windowWidthDip: 800,
            queryBoxHeightDip: 42);

        Assert.Equal(expectedLeft, left);
        Assert.Equal(expectedTop, top);
    }

    [Fact]
    public void CalculatePosition_Custom_ConvertsWorkingAreaPlusOffsetToDip()
    {
        Rect screen = new(1920, 0, 2560, 1440);

        var (left, top) = WindowPositionCalculator.CalculatePosition(
            DisplayPosition.Custom,
            screen,
            dpiScaleX: 2.0,
            dpiScaleY: 2.0,
            windowWidthDip: 700,
            queryBoxHeightDip: 42,
            customLeftPx: 200,
            customTopPx: 100);

        Assert.Equal((1920 + 200) / 2, left);
        Assert.Equal(100 / 2, top);
    }

    [Fact]
    public void AdjustForResolutionChange_ScalesProportionallyAndClampsWithinVirtualScreen()
    {
        var (left, top) = WindowPositionCalculator.AdjustForResolutionChange(
            currentLeft: 500,
            currentTop: 200,
            previousWidth: 1920,
            previousHeight: 1080,
            screenLeft: 0,
            screenTop: 0,
            screenWidth: 3840,
            screenHeight: 2160,
            previousDpiX: 96,
            previousDpiY: 96,
            currentDpiX: 96,
            currentDpiY: 96,
            windowWidthDip: 800,
            windowHeightDip: 400);

        Assert.Equal(1000, left);
        Assert.Equal(400, top);

        // Extreme scale gets clamped to virtual screen bounds
        var (clampedLeft, clampedTop) = WindowPositionCalculator.AdjustForResolutionChange(
            currentLeft: 1800,
            currentTop: 1000,
            previousWidth: 1920,
            previousHeight: 1080,
            screenLeft: 0,
            screenTop: 0,
            screenWidth: 1920,
            screenHeight: 1080,
            previousDpiX: 96,
            previousDpiY: 96,
            currentDpiX: 192,
            currentDpiY: 192,
            windowWidthDip: 800,
            windowHeightDip: 300);

        Assert.Equal(1120, clampedLeft);
        Assert.Equal(780, clampedTop);
    }
}

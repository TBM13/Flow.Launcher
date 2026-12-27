using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Flow.Launcher.Interop;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Interop;

[Collection(WpfUiCollection.Name)]
public class WindowHelperTests
{
    [Fact]
    public void TryGetWindowHandle_ReturnsZeroForNullAndUnshownWindowAndHandleOnceCreated()
    {
        Assert.Equal(0, WindowHelper.TryGetWindowHandle(null));

        StaThreadHelper.Run(() =>
        {
            Window window = new()
            {
                Width = 100,
                Height = 100,
                ShowActivated = false,
                ShowInTaskbar = false
            };

            Assert.Equal(0, WindowHelper.TryGetWindowHandle(window));

            try
            {
                nint ensured = WindowHelper.GetWindowHandle(window, ensure: true);
                Assert.NotEqual(0, ensured);
                Assert.Equal(ensured, WindowHelper.TryGetWindowHandle(window));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void CloakUntilRendered_ThrowsOnNullWindow()
    {
        Assert.Throws<ArgumentNullException>(() => WindowHelper.CloakUntilRendered(null!));
    }

    [Theory]
    [InlineData(WindowStyle.SingleBorderWindow, SizeToContent.Manual)]
    [InlineData(WindowStyle.ToolWindow, SizeToContent.Height)]
    public void CloakUntilRendered_CloaksWhileShowingAndUncloaksOnContentRendered(
        WindowStyle windowStyle,
        SizeToContent sizeToContent)
    {
        Assert.SkipUnless(OperatingSystem.IsWindowsVersionAtLeast(10, 0), "Requires Windows 10 or later.");

        StaThreadHelper.Run(() =>
        {
            bool sawCloakedWhileVisible = false;
            bool sawUncloakedOnContentRendered = false;

            Window window = new()
            {
                Width = 300,
                Height = sizeToContent == SizeToContent.Height ? double.NaN : 200,
                WindowStyle = windowStyle,
                SizeToContent = sizeToContent,
                ShowActivated = false,
                ShowInTaskbar = false,
                Left = 100,
                Top = 100,
                Content = new Border { Height = 120, Child = new TextBlock { Text = "Test" } }
            };

            // Added before SourceInitialized, so this runs before CloakUntilRendered's ContentRendered handler
            window.ContentRendered += (_, _) =>
            {
                nint hwnd = new WindowInteropHelper(window).Handle;
                sawCloakedWhileVisible = !WindowHelper.IsWindowVisible(hwnd);

                window.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    sawUncloakedOnContentRendered = WindowHelper.IsWindowVisible(hwnd);
                    window.Close();
                });
            };

            WindowHelper.CloakUntilRendered(window);

            window.ShowDialog();

            Assert.True(sawCloakedWhileVisible);
            Assert.True(sawUncloakedOnContentRendered);
        });
    }

    [Fact]
    public void CloakUntilRendered_WithExistingHiddenHandle_CloaksThenUncloaks()
    {
        Assert.SkipUnless(OperatingSystem.IsWindowsVersionAtLeast(10, 0), "Requires Windows 10 or later.");

        StaThreadHelper.Run(() =>
        {
            bool sawCloakedBeforeReveal = false;
            bool sawUncloakedAfterReveal = false;

            Window window = new()
            {
                Width = 200,
                Height = 150,
                ShowActivated = false,
                ShowInTaskbar = false,
                Left = 100,
                Top = 100,
                Content = new TextBlock { Text = "Test" }
            };

            nint hwnd = new WindowInteropHelper(window).EnsureHandle();
            window.ContentRendered += (_, _) =>
            {
                sawCloakedBeforeReveal = !WindowHelper.IsWindowVisible(hwnd);
            };

            WindowHelper.CloakUntilRendered(window);

            window.ContentRendered += (_, _) =>
            {
                sawUncloakedAfterReveal = WindowHelper.IsWindowVisible(hwnd);
                window.Close();
            };

            window.ShowDialog();

            Assert.True(sawCloakedBeforeReveal);
            Assert.True(sawUncloakedAfterReveal);
        });
    }

    [Fact]
    public void CloakUntilRendered_AlreadyVisibleWindow_RemainsVisible()
    {
        Assert.SkipUnless(OperatingSystem.IsWindowsVersionAtLeast(10, 0), "Requires Windows 10 or later.");

        StaThreadHelper.Run(() =>
        {
            Window window = new()
            {
                Width = 200,
                Height = 150,
                ShowActivated = false,
                ShowInTaskbar = false,
                Left = 100,
                Top = 100,
                Content = new TextBlock { Text = "Test" }
            };

            try
            {
                window.Show();
                nint hwnd = new WindowInteropHelper(window).Handle;
                Assert.True(WindowHelper.IsWindowVisible(hwnd));

                WindowHelper.CloakUntilRendered(window);
                Assert.True(WindowHelper.IsWindowVisible(hwnd));
            }
            finally
            {
                window.Close();
            }
        });
    }
}

using System.Windows;
using System.Windows.Interop;
using Flow.Launcher.Interop;

namespace Flow.Launcher.Plugin.ColorPicker.UI;

public partial class ScreenCaptureOverlayWindow : Window
{
    private readonly Rect _physicalBounds;
    private readonly bool _activateOnShow;

    public ScreenCaptureOverlayWindow(Rect physicalBounds, bool activateOnShow)
    {
        _physicalBounds = physicalBounds;
        _activateOnShow = activateOnShow;
        ShowActivated = activateOnShow;
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0)
            return;

        WindowHelper.HideFromAltTab(hwnd);
        WindowHelper.ExcludeFromCapture(hwnd);
        WindowHelper.MoveWindowPhysical(
            hwnd,
            (int)Math.Round(_physicalBounds.Left),
            (int)Math.Round(_physicalBounds.Top),
            Math.Max(1, (int)Math.Round(_physicalBounds.Width)),
            Math.Max(1, (int)Math.Round(_physicalBounds.Height)),
            topmost: true,
            noActivate: !_activateOnShow);
    }
}

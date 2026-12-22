using System.Windows;
using Flow.Launcher.Interop;

namespace Flow.Launcher.Settings;

public partial class SettingWindow : Window
{
    private readonly SettingViewModel _vm;
    public SettingWindow(SettingViewModel vm)
    {
        DataContext = _vm = vm;
        WindowState = _vm.Settings.SettingWindowMaximized ? WindowState.Maximized : WindowState.Normal;
        InitializeComponent();
        WindowHelper.CloakUntilRendered(this);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _vm.SaveAllSettings();
    }

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (IsActive && WindowState != WindowState.Minimized)
            _vm.Settings.SettingWindowMaximized = WindowState == WindowState.Maximized;
    }

    private void NavigationView_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs args)
    {
        if (IsLoaded)
            PageScrollViewer.ScrollToTop();
    }
}

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Flow.Launcher.Interop;
using Flow.Launcher.Settings.Pages;

namespace Flow.Launcher.Settings;

public partial class SettingWindow : Window
{
    private readonly SettingViewModel _vm;
    private readonly SettingsPluginsViewModel? _pluginsVm;
    private double _pluginListScrollOffset;

    public SettingWindow(SettingViewModel vm)
    {
        DataContext = _vm = vm;
        WindowState = _vm.Settings.SettingWindowMaximized ? WindowState.Maximized : WindowState.Normal;
        InitializeComponent();
        WindowHelper.CloakUntilRendered(this);

        _pluginsVm = _vm.Pages.OfType<SettingsPluginsViewModel>().FirstOrDefault();
        if (_pluginsVm is not null)
            _pluginsVm.PropertyChanged += OnPluginsViewModelPropertyChanged;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_pluginsVm is not null)
            _pluginsVm.PropertyChanged -= OnPluginsViewModelPropertyChanged;

        base.OnClosed(e);
        _vm.SaveAllSettings();
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);

        if (e.ChangedButton == MouseButton.XButton1 && TryNavigateBackFromPluginDetail())
            e.Handled = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        bool isBackShortcut = e.Key == Key.BrowserBack
            || (e.Key == Key.System && e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt);

        if (isBackShortcut && TryNavigateBackFromPluginDetail())
            e.Handled = true;
    }

    private bool TryNavigateBackFromPluginDetail()
    {
        if (_vm.CurrentPage is SettingsPluginsViewModel { IsShowingDetail: true } pluginsVm)
        {
            pluginsVm.BackToPluginsCommand.Execute(null);
            return true;
        }

        return false;
    }

    private void OnPluginsViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsLoaded
            || e.PropertyName != nameof(SettingsPluginsViewModel.SelectedPlugin)
            || _pluginsVm is null
            || !ReferenceEquals(_vm.CurrentPage, _pluginsVm))
            return;

        if (_pluginsVm.IsShowingDetail)
        {
            _pluginListScrollOffset = PageScrollViewer.VerticalOffset;
            PageScrollViewer.ScrollToTop();
        }
        else
        {
            double targetOffset = _pluginListScrollOffset;
            Dispatcher.InvokeAsync(() => PageScrollViewer.ScrollToVerticalOffset(targetOffset), DispatcherPriority.Loaded);
        }
    }

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (IsActive && WindowState != WindowState.Minimized)
            _vm.Settings.SettingWindowMaximized = WindowState == WindowState.Maximized;
    }

    private void NavigationView_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        _pluginListScrollOffset = 0;
        if (IsLoaded)
            PageScrollViewer.ScrollToTop();
    }

    private void NavigationView_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm.CurrentPage is not SettingsPluginsViewModel { IsShowingDetail: true } pluginsVm)
            return;

        DependencyObject? current = e.OriginalSource as DependencyObject;
        while (current is not null and not ListBoxItem)
        {
            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        if (current is ListBoxItem item && ReferenceEquals(item.DataContext, pluginsVm))
            pluginsVm.BackToPluginsCommand.Execute(null);
    }
}

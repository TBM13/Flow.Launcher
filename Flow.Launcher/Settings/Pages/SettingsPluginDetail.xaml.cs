using System.ComponentModel;
using Flow.Launcher.ViewModel;

namespace Flow.Launcher.Settings.Pages;

public partial class SettingsPluginDetail
{
    private PluginViewModel? _subscribedVm;

    public SettingsPluginDetail()
    {
        InitializeComponent();

        DataContextChanged += (_, e) =>
        {
            Unsubscribe();
            PluginSettingsControl.Content = null;

            if (e.NewValue is PluginViewModel vm)
                Attach(vm);
        };

        Loaded += (_, _) =>
        {
            if (DataContext is PluginViewModel vm && !ReferenceEquals(_subscribedVm, vm))
                Attach(vm);
        };

        Unloaded += (_, _) =>
        {
            Unsubscribe();
            PluginSettingsControl.Content = null;
        };
    }

    private void Attach(PluginViewModel vm)
    {
        _subscribedVm = vm;
        vm.PropertyChanged += OnViewModelPropertyChanged;
        SyncPluginSettings(vm);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PluginViewModel.PluginState) or nameof(PluginViewModel.CanConfigure) or ""
            && sender is PluginViewModel vm)
        {
            SyncPluginSettings(vm);
        }
    }

    private void SyncPluginSettings(PluginViewModel vm)
    {
        if (!vm.CanConfigure)
        {
            PluginSettingsControl.Content = null;
        }
        else if (PluginSettingsControl.Content is null)
        {
            PluginSettingsControl.Content = vm.TryCreateSettingPanel();
        }
    }

    private void Unsubscribe()
    {
        if (_subscribedVm is null)
            return;

        _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
        _subscribedVm = null;
    }
}

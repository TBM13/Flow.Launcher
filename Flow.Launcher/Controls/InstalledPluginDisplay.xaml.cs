using System.ComponentModel;
using Flow.Launcher.ViewModel;

namespace Flow.Launcher.Controls;

public partial class InstalledPluginDisplay
{
    private PluginViewModel? _subscribedVm;

    public InstalledPluginDisplay()
    {
        InitializeComponent();

        DataContextChanged += (_, e) =>
        {
            Unsubscribe();

            if (e.NewValue is PluginViewModel vm)
            {
                _subscribedVm = vm;
                vm.PropertyChanged += OnViewModelPropertyChanged;
                SyncSettingsState(vm);
            }
            else
            {
                PluginExpander.IsExpanded = false;
                PluginSettingsControl.Content = null;
            }
        };

        Unloaded += (_, _) => Unsubscribe();

        Loaded += (_, _) =>
        {
            if (DataContext is PluginViewModel vm && !ReferenceEquals(_subscribedVm, vm))
            {
                _subscribedVm = vm;
                vm.PropertyChanged += OnViewModelPropertyChanged;
                SyncSettingsState(vm);
            }
        };

        PluginExpander.Expanded += (_, _) =>
        {
            if (DataContext is PluginViewModel { CanExpand: true } vm
                && PluginSettingsControl.Content is null
                && PluginExpander.IsExpanded)
            {
                PluginSettingsControl.Content = vm.TryCreateSettingPanel();
            }
        };

        PluginExpander.Collapsed += (_, _) =>
        {
            if (DataContext is PluginViewModel { CanExpand: false })
                PluginSettingsControl.Content = null;
        };
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PluginViewModel.PluginState) or nameof(PluginViewModel.CanExpand) or ""
            && sender is PluginViewModel vm)
        {
            SyncSettingsState(vm);
        }
    }

    private void SyncSettingsState(PluginViewModel vm)
    {
        if (!vm.CanExpand)
        {
            PluginExpander.IsExpanded = false;
            PluginSettingsControl.Content = null;
        }
        else if (PluginExpander.IsExpanded && PluginSettingsControl.Content is null)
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

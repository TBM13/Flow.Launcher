using System.Windows;
using System.Windows.Controls;
using Flow.Launcher.Plugin.ColorPicker.ViewModels;

namespace Flow.Launcher.Plugin.ColorPicker.Views;

public partial class ColorPickerSettings : UserControl
{
    private readonly SettingsViewModel _viewModel;

    public ColorPickerSettings(SettingsViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.ClearHistory();
    }
}

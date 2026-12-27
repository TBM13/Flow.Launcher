using PowerLauncher.Plugin.Explorer.ViewModels;

namespace PowerLauncher.Plugin.Explorer.Views;

public partial class ExplorerSettings
{
    public ExplorerSettings(SettingsViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}

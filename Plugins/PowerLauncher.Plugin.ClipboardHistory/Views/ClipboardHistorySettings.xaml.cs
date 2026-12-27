using System.Windows.Controls;
using PowerLauncher.Plugin.ClipboardHistory.ViewModels;

namespace PowerLauncher.Plugin.ClipboardHistory.Views;

public partial class ClipboardHistorySettings : UserControl
{
    public ClipboardHistorySettings(SettingsViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}

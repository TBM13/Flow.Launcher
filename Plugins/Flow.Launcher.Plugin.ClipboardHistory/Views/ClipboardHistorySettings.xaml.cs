using System.Windows.Controls;
using Flow.Launcher.Plugin.ClipboardHistory.ViewModels;

namespace Flow.Launcher.Plugin.ClipboardHistory.Views;

public partial class ClipboardHistorySettings : UserControl
{
    public ClipboardHistorySettings(SettingsViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}

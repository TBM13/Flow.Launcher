using System.Windows;
using System.Windows.Input;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Interop;
using Flow.Launcher.ViewModel;

namespace Flow.Launcher.Windows;

public partial class ActionKeywords
{
    private readonly PluginViewModel _pluginViewModel;
    private readonly ActionKeywordsViewModel _viewModel;

    public ActionKeywords(
        PluginViewModel pluginViewModel,
        PluginManager pluginManager,
        IReadOnlyList<string> defaultActionKeywords,
        bool defaultGlobalQueryEnabled)
    {
        InitializeComponent();
        WindowHelper.CloakUntilRendered(this);

        _pluginViewModel = pluginViewModel;
        _viewModel = new ActionKeywordsViewModel(
            pluginViewModel.PluginMetadata,
            pluginViewModel.Image,
            pluginManager,
            defaultActionKeywords,
            defaultGlobalQueryEnabled);
        DataContext = _viewModel;
    }

    private void ActionKeyword_OnLoaded(object sender, RoutedEventArgs e)
    {
        NewKeywordBox.Focus();
    }

    private void NewKeywordBox_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || string.IsNullOrWhiteSpace(_viewModel.NewKeywordText))
            return;

        // Add the keyword chip instead of submitting the dialog; pressing Enter again with an empty box saves.
        e.Handled = true;
        if (_viewModel.AddKeywordCommand.CanExecute(null))
        {
            _viewModel.AddKeywordCommand.Execute(null);
            NewKeywordBox.Focus();
        }
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Close();
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.TrySave())
        {
            NewKeywordBox.Focus();
            return;
        }

        _pluginViewModel.OnActionKeywordsTextChanged();
        Close();
    }
}

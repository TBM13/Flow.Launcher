using System.Windows;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Interop;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.ViewModel;

namespace Flow.Launcher.Windows;

public partial class ActionKeywords
{
    private readonly PluginMetadata _plugin;
    private readonly PluginViewModel _pluginViewModel;
    private readonly PluginManager _pluginManager;

    public ActionKeywords(PluginViewModel pluginViewModel, PluginManager pluginManager)
    {
        InitializeComponent();
        WindowHelper.CloakUntilRendered(this);
        _plugin = pluginViewModel.PluginMetadata;
        _pluginViewModel = pluginViewModel;
        _pluginManager = pluginManager;
    }

    private void ActionKeyword_OnLoaded(object sender, RoutedEventArgs e)
    {
        tbOldActionKeyword.Text = string.Join(' ', _plugin.ActionKeywords);
        tbAction.Text = tbOldActionKeyword.Text;
        tbAction.SelectAll();
        tbAction.Focus();
    }

    private void BtnCancel_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Close();
    }

    private void btnDone_OnClick(object sender, RoutedEventArgs _)
    {
        var oldActionKeywords = _plugin.ActionKeywords;

        List<string> newActionKeywords = [.. tbAction.Text
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)];

        if (newActionKeywords.Count == 0)
            newActionKeywords.Add(Query.GlobalPluginWildcard);

        List<string> addedActionKeywords = [.. newActionKeywords.Except(oldActionKeywords)];
        List<string> removedActionKeywords = [.. oldActionKeywords.Except(newActionKeywords)];

        if (addedActionKeywords.Any(_pluginManager.ActionKeywordRegistered))
        {
            MessageBox.Show(this, "This new Action Keyword is already assigned to another plugin, please choose a different one");
            return;
        }

        if (addedActionKeywords.Count == 0 && removedActionKeywords.Count == 0)
        {
            MessageBox.Show(this, "This new Action Keyword is the same as old, please choose a different one");
            return;
        }

        ReplaceActionKeyword(_plugin.ID, removedActionKeywords, addedActionKeywords);
    }

    private void ReplaceActionKeyword(string id, IReadOnlyList<string> removedActionKeywords, IReadOnlyList<string> addedActionKeywords)
    {
        foreach (var actionKeyword in removedActionKeywords)
        {
            _pluginManager.RemoveActionKeyword(id, actionKeyword);
        }
        foreach (var actionKeyword in addedActionKeywords)
        {
            _pluginManager.AddActionKeyword(id, actionKeyword);
        }

        // Update action keywords text and close window
        _pluginViewModel.OnActionKeywordsTextChanged();
        Close();
    }
}

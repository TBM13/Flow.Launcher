using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.ViewModel;

public partial class ActionKeywordsViewModel : ObservableObject
{
    private readonly PluginMetadata _plugin;
    private readonly PluginManager _pluginManager;
    private readonly List<string> _defaultActionKeywords;
    private string? _pendingInputError;

    public string PluginName => _plugin.Name;
    public ImageSource PluginIcon { get; }
    public string WindowTitle => $"{_plugin.Name} — Action Keywords";

    public ObservableCollection<string> Keywords { get; } = [];

    [ObservableProperty]
    public partial bool IsGlobal { get; set; }

    [ObservableProperty]
    public partial string NewKeywordText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    public partial string? ValidationMessage { get; set; }

    public bool HasValidationMessage => !string.IsNullOrEmpty(ValidationMessage);
    public bool HasKeywords => Keywords.Count > 0;
    public bool HasNoKeywords => Keywords.Count == 0;
    public string EmptyKeywordsMessage => IsGlobal
        ? "No specific keywords — runs on all queries."
        : "Add at least one keyword or enable global search.";

    public bool HasDefaults => _defaultActionKeywords.Count > 0;

    public bool CanSave
    {
        get
        {
            if (_pendingInputError is not null)
                return false;

            if (IsGlobal || Keywords.Count > 0)
                return true;

            return HasPendingTrigger(ParseTokens(NewKeywordText));
        }
    }

    public ActionKeywordsViewModel(
        PluginMetadata plugin,
        ImageSource pluginIcon,
        PluginManager pluginManager,
        IReadOnlyList<string> defaultActionKeywords)
    {
        _plugin = plugin;
        PluginIcon = pluginIcon;
        _pluginManager = pluginManager;
        _defaultActionKeywords = [.. defaultActionKeywords.Distinct(StringComparer.Ordinal)];

        Keywords.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasKeywords));
            OnPropertyChanged(nameof(HasNoKeywords));
            UpdateState();
        };

        ApplyKeywords(_plugin.ActionKeywords);
        UpdateState();
    }

    partial void OnIsGlobalChanged(bool value)
    {
        OnPropertyChanged(nameof(EmptyKeywordsMessage));
        UpdateState();
    }

    partial void OnNewKeywordTextChanged(string value)
    {
        UpdateState();
    }

    private void ApplyKeywords(IEnumerable<string> keywords)
    {
        IsGlobal = false;
        Keywords.Clear();

        foreach (string keyword in keywords.Distinct(StringComparer.Ordinal))
        {
            if (keyword == Query.GlobalPluginWildcard)
                IsGlobal = true;
            else if (!string.IsNullOrWhiteSpace(keyword))
                Keywords.Add(keyword);
        }
    }

    private static List<string> ParseTokens(string text) =>
        [.. text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)];

    private string? ValidatePendingTokens(IReadOnlyList<string> tokens, bool reportDuplicates)
    {
        foreach (string token in tokens)
        {
            if (token == Query.GlobalPluginWildcard)
                return $"'{Query.GlobalPluginWildcard}' is reserved for global queries. Use the toggle above instead.";

            PluginMetadata? owner = _pluginManager.GetPluginForActionKeyword(token);
            if (owner is not null && owner.ID != _plugin.ID)
                return $"'{token}' is already used by {owner.Name}.";

            if (reportDuplicates && Keywords.Contains(token, StringComparer.Ordinal))
                return $"'{token}' is already added.";
        }

        return null;
    }

    private bool HasPendingTrigger(IReadOnlyList<string> tokens)
    {
        foreach (string token in tokens)
        {
            if (token != Query.GlobalPluginWildcard && !Keywords.Contains(token, StringComparer.Ordinal))
                return true;
        }

        return false;
    }

    private void UpdateState()
    {
        List<string> tokens = ParseTokens(NewKeywordText);
        _pendingInputError = tokens.Count > 0 ? ValidatePendingTokens(tokens, reportDuplicates: true) : null;

        if (_pendingInputError is not null)
        {
            ValidationMessage = _pendingInputError;
        }
        else if (!IsGlobal && Keywords.Count == 0 && !HasPendingTrigger(tokens))
        {
            ValidationMessage = "Add at least one keyword or enable global search.";
        }
        else
        {
            ValidationMessage = null;
        }

        AddKeywordCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanSave));
    }

    private bool CanAddKeyword() =>
        !string.IsNullOrWhiteSpace(NewKeywordText) && _pendingInputError is null;

    [RelayCommand(CanExecute = nameof(CanAddKeyword))]
    private void AddKeyword()
    {
        List<string> tokens = ParseTokens(NewKeywordText);
        if (tokens.Count == 0)
            return;

        string? error = ValidatePendingTokens(tokens, reportDuplicates: true);
        if (error is not null)
        {
            ValidationMessage = error;
            return;
        }

        foreach (string token in tokens)
        {
            if (!Keywords.Contains(token, StringComparer.Ordinal))
                Keywords.Add(token);
        }

        NewKeywordText = string.Empty;
        UpdateState();
    }

    [RelayCommand]
    private void RemoveKeyword(string? keyword)
    {
        if (keyword is null)
            return;

        Keywords.Remove(keyword);
    }

    private bool CanReset()
    {
        if (_defaultActionKeywords.Count == 0)
            return false;

        HashSet<string> defaults = new(_defaultActionKeywords, StringComparer.Ordinal);
        HashSet<string> current = BuildCurrentKeywordSet();
        return !defaults.SetEquals(current);
    }

    [RelayCommand(CanExecute = nameof(CanReset))]
    private void Reset()
    {
        if (_defaultActionKeywords.Count == 0)
            return;

        NewKeywordText = string.Empty;
        ApplyKeywords(_defaultActionKeywords);
        UpdateState();
    }

    private HashSet<string> BuildCurrentKeywordSet()
    {
        HashSet<string> set = new(Keywords, StringComparer.Ordinal);
        if (IsGlobal)
            set.Add(Query.GlobalPluginWildcard);
        return set;
    }

    /// <summary>
    /// Validates, commits any pending keyword input, and applies changes to <see cref="PluginManager"/>.
    /// Returns <see langword="true"/> when the dialog can close.
    /// </summary>
    public bool TrySave()
    {
        if (!string.IsNullOrWhiteSpace(NewKeywordText))
        {
            List<string> pendingTokens = ParseTokens(NewKeywordText);
            string? pendingError = ValidatePendingTokens(pendingTokens, reportDuplicates: true);
            if (pendingError is not null)
            {
                ValidationMessage = pendingError;
                return false;
            }

            foreach (string token in pendingTokens)
            {
                if (!Keywords.Contains(token, StringComparer.Ordinal))
                    Keywords.Add(token);
            }

            NewKeywordText = string.Empty;
        }

        if (!IsGlobal && Keywords.Count == 0)
        {
            ValidationMessage = "Add at least one keyword or enable global search.";
            return false;
        }

        List<string> newActionKeywords = [];
        if (IsGlobal)
            newActionKeywords.Add(Query.GlobalPluginWildcard);
        newActionKeywords.AddRange(Keywords);

        List<string> oldActionKeywords = _plugin.ActionKeywords;
        List<string> added = [.. newActionKeywords.Except(oldActionKeywords, StringComparer.Ordinal)];
        List<string> removed = [.. oldActionKeywords.Except(newActionKeywords, StringComparer.Ordinal)];

        foreach (string addedKeyword in added)
        {
            PluginMetadata? owner = _pluginManager.GetPluginForActionKeyword(addedKeyword);
            if (owner is not null && owner.ID != _plugin.ID)
            {
                ValidationMessage = $"'{addedKeyword}' is already used by {owner.Name}.";
                return false;
            }
        }

        foreach (string actionKeyword in removed)
            _pluginManager.RemoveActionKeyword(_plugin.ID, actionKeyword);

        foreach (string actionKeyword in added)
            _pluginManager.AddActionKeyword(_plugin.ID, actionKeyword);

        return true;
    }
}

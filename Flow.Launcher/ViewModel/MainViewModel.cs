using System.Buffers;
using System.Collections.Frozen;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flow.Launcher.Controls;
using Flow.Launcher.Core;
using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.Core.Storage;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;
using Microsoft.Extensions.Logging;

namespace Flow.Launcher.ViewModel;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly PluginSDK.Logging.Logger<MainViewModel> _logger;
    private readonly ISettingsAPI _settings;
    private readonly PluginManager _pluginManager;
    private readonly IImageLoader _imageLoader;
    private readonly IStringMatcher _stringMatcher;
    private readonly Action<string> _copyToClipboard;

    private Query? _lastQuery;
    private bool _lastQueryWasHome;
    private volatile string[] _lastActivePluginIds = [];

    private readonly IStorage<UserSelectedRecord> _userSelectedRecordStorage;
    private readonly UserSelectedRecord _userSelectedRecord;

    private CancellationTokenSource? _updateSource; // Used to cancel old query flows
    private string? _lastPluginIconPath;

    private readonly ResultsViewModel _results, _contextMenu;
    private List<Result>? _contextMenuItems;
    private bool _selectAllOnNextShow;

    internal event Action? BeforeShow;
    internal event Action? CaretMoveToEndRequested;
    internal event Action? SelectAllQueryRequested;

    public MainViewModel(
        ILoggerFactory loggerFactory,
        ISettingsAPI settings,
        PluginManager pluginManager,
        IImageLoader imageLoader,
        IStringMatcher stringMatcher,
        IClipboardAPI clipboard)
        : this(
            loggerFactory,
            settings,
            pluginManager,
            imageLoader,
            stringMatcher,
            new JsonStorage<UserSelectedRecord>(
                loggerFactory, Path.Combine(DataLocation.SettingsDirectory, "UserSelectedRecord.json")),
            text => clipboard.Copy(text, directCopy: false))
    {
    }

    internal MainViewModel(
        ILoggerFactory loggerFactory,
        ISettingsAPI settings,
        PluginManager pluginManager,
        IImageLoader imageLoader,
        IStringMatcher stringMatcher,
        IStorage<UserSelectedRecord> userSelectedRecordStorage,
        Action<string>? copyToClipboard = null)
    {
        _logger = new(loggerFactory);
        _pluginManager = pluginManager;
        _imageLoader = imageLoader;
        _stringMatcher = stringMatcher;
        _copyToClipboard = copyToClipboard ?? (static _ => { });

        _lastQuery = null;

        _settings = settings;
        _settings.PropertyChanged += OnSettingsPropertyChanged;

        _userSelectedRecordStorage = userSelectedRecordStorage;
        _userSelectedRecord = _userSelectedRecordStorage.TryLoad();

        _contextMenu = new ResultsViewModel(_settings)
        {
            LeftClickResultCommand = OpenResultCommand,
            RightClickResultCommand = LoadContextMenuCommand,
        };
        _results = new ResultsViewModel(_settings)
        {
            LeftClickResultCommand = OpenResultCommand,
            RightClickResultCommand = LoadContextMenuCommand,
        };
        SelectedResults = _results;
        LateSelectedResults = SelectedResults;

        _results.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(_results.SelectedItem)
                && !_results.IsUpdating
                && IsPreviewVisible)
            {
                PreviewSelectedItem = _results.SelectedItem;
                if (PreviewSelectedItem is { Result.PreviewPanel: null })
                    _ = PreviewSelectedItem.LoadPreviewImageAsync();
            }
        };
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(_settings.WindowWidth):
                OnPropertyChanged(nameof(MainWindowWidth));
                break;
            case nameof(_settings.MaxResultsToShow):
                OnPropertyChanged(nameof(PreviewMaxHeight));
                OnPropertyChanged(nameof(PreviewMinHeight));
                break;
        }
    }

    public void ReQuery()
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.InvokeAsync(ReQuery);
            return;
        }

        if (!ContextMenuSelected)
        {
            // When we are re-querying, we should not delay the query
            _ = QueryResultsAsync(isReQuery: true);
        }
    }

    public void ReQuery(bool reselect)
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.InvokeAsync(() => ReQuery(reselect));
            return;
        }

        if (ContextMenuSelected)
            SelectedResults = _results;

        // When we are re-querying, we should not delay the query
        _ = QueryResultsAsync(isReQuery: true, reSelect: reselect);
    }

    [RelayCommand]
    internal async Task LoadContextMenuAsync()
    {
        if (!ContextMenuSelected)
        {
            // When switch to ContextMenu from QueryResults, but no item being chosen or it has no context menu, should do nothing
            // i.e. Shift+Enter/Ctrl+O right after Alt + Space, or Right arrow on a result without context menu, should do nothing
            var selected = _results.SelectedItem;
            if (selected?.PluginID is null
                || _pluginManager.GetPluginForId(selected.PluginID)?.Plugin is not IContextMenu)
                return;

            var context = CreateActionContext(selected);
            var results = await _pluginManager.GetContextMenusForPluginAsync(selected.PluginID, selected.Result, context);
            if (ContextMenuSelected || _results.SelectedItem != selected || results.Count == 0)
                return;

            _contextMenuItems = results;
            SelectedResults = _contextMenu;
        }
        else
            SelectedResults = _results;
    }

    internal void Backspace()
    {
        if (_lastQuery is null)
        {
            _logger.LogError($"Backspace command called but _lastQuery is null");
            return;
        }

        string actionKeyword = _lastQuery.ActionKeyword.Length == 0
            ? string.Empty
            : _lastQuery.ActionKeyword + ' ';

        ReadOnlySpan<char> search = _lastQuery.Search;
        if (search.Length > 0 && search[^1] is '\\' or '/')
            search = search[..^1];

        int lastSeparatorIndex = search.LastIndexOfAny('\\', '/');
        search = lastSeparatorIndex >= 0 ? search[..(lastSeparatorIndex + 1)] : string.Empty;

        ChangeQueryText($"{actionKeyword}{search}");
    }

    internal void AutocompleteQuery()
    {
        Result? result = SelectedResults.SelectedItem?.Result;
        if (result is not null && !ContextMenuSelected)
        {
            if (result.AutocompleteText.HasValue)
            {
                string autocompleteText = result.AutocompleteText.Value.text;
                if (!result.AutocompleteText.Value.prependActionKeyword)
                    ChangeQueryText(autocompleteText);
                else
                {
                    string actionKeyword = string.IsNullOrEmpty(_lastQuery?.ActionKeyword)
                        ? string.Empty
                        : _lastQuery.ActionKeyword + ' ';

                    ChangeQueryText(actionKeyword + autocompleteText);
                }
            }
        }
    }

    [RelayCommand]
    internal async Task OpenResultAsync()
    {
        var selectedItem = SelectedResults.SelectedItem;
        if (selectedItem is null)
            return;

        bool isContextMenu = ContextMenuSelected;
        Query? executedQuery = _lastQuery;
        var result = selectedItem.Result;
        var context = CreateActionContext(selectedItem);
        var hideWindow = await result.ExecuteAsync(context);

        if (hideWindow)
            Hide();

        // Record user selected result for result ranking (skip context-menu, navigation, and failed actions)
        if (!isContextMenu && hideWindow)
            _userSelectedRecord.Add(result, executedQuery);
    }

    internal ActionContext CreateActionContext(ResultViewModel selectedItem)
    {
        Point position = selectedItem.GetScreenCenterPoint?.Invoke() ?? default;
        return new ActionContext
        {
            ResultPosition = position
        };
    }

    #region BasicCommands

    [RelayCommand]
    internal void Esc()
    {
        if (ContextMenuSelected)
            SelectedResults = _results;
        else
            Hide();
    }

    public void CopyAlternative()
    {
        string? copyText = _results.SelectedItem?.Result.CopyText;
        if (copyText is not null)
            _copyToClipboard(copyText);
    }

    #endregion

    #region ViewModel Properties

    [ObservableProperty]
    public partial string QueryText { get; set; } = string.Empty;

    internal void IncreaseWidth()
    {
        MainWindowWidth += Const.WindowWidthStep;
        MainWindowLeft -= Const.WindowWidthStep / 2;
    }

    internal void DecreaseWidth()
    {
        double newWidth = Math.Max(Const.MinWindowWidth, MainWindowWidth - Const.WindowWidthStep);
        double delta = MainWindowWidth - newWidth;
        if (delta <= 0)
            return;

        MainWindowWidth = newWidth;
        MainWindowLeft += delta / 2;
    }

    internal void IncreaseMaxResult()
    {
        if (_settings.MaxResultsToShow < Const.MaxResultsToShow)
            _settings.MaxResultsToShow++;
    }

    internal void DecreaseMaxResult()
    {
        if (_settings.MaxResultsToShow > Const.MinResultsToShow)
            _settings.MaxResultsToShow--;
    }

    /// <summary>
    /// we need move cursor to end when we manually changed query
    /// but we don't want to move cursor to end when query is updated from TextBox
    /// </summary>
    /// <param name="queryText"></param>
    /// <param name="isReQuery">Force query even when Query Text doesn't change</param>
    public void ChangeQueryText(string queryText, bool isReQuery = false)
    {
        // Must check access so that we will not block the UI thread which causes window visibility issue
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.InvokeAsync(() => ChangeQueryText(queryText, isReQuery));
            return;
        }

        if (QueryText != queryText)
        {
            // Change query text first
            QueryText = queryText;
            // When we are changing query from codes, we should not delay the query
            Query(isReQuery: false);
        }
        else if (isReQuery)
        {
            // When we are re-querying, we should not delay the query
            Query(isReQuery: true);
        }

        CaretMoveToEndRequested?.Invoke();
    }

    private string _queryTextBeforeLeaveResults = string.Empty;
    public ResultsViewModel SelectedResults
    {
        get;
        private set
        {
            if (ReferenceEquals(field, value))
                return;

            bool isInitialAssignment = field is null;
            field = value;
            OnPropertyChanged();

            if (isInitialAssignment)
                return;

            if (!ContextMenuSelected)
            {
                // Returning from context menu: restore query text and caret without re-running the query
                _contextMenuItems = null;
                QueryText = _queryTextBeforeLeaveResults;
                CaretMoveToEndRequested?.Invoke();
            }
            else
            {
                _queryTextBeforeLeaveResults = QueryText;
                QueryText = string.Empty;
                QueryContextMenu();
            }

            // Update LateSelectedResults later so UI doesn't flicker when entering context menu
            LateSelectedResults = field;
        }
    }

    [ObservableProperty]
    public partial ResultsViewModel LateSelectedResults { get; private set; }

    [ObservableProperty]
    public partial Visibility MainWindowVisibility { get; set; }

    // This is to be used for determining the visibility status of the main window instead of MainWindowVisibility
    // because it is more accurate and reliable representation than using Visibility as a condition check
    [ObservableProperty]
    public partial bool MainWindowVisibilityStatus { get; set; } = false;

    public double MainWindowWidth
    {
        get => _settings.WindowWidth;
        set
        {
            if (!MainWindowVisibilityStatus) return;
            _settings.WindowWidth = value;
        }
    }

    [ObservableProperty]
    public partial double MainWindowLeft { get; set; }

    [ObservableProperty]
    public partial ImageSource? PluginIconSource { get; private set; } = null;

    #endregion

    #region Preview

    private DefaultPreview? _defaultPreview;
    public ResultViewModel? PreviewSelectedItem
    {
        get => field;
        set
        {
            if (ReferenceEquals(field, value))
                return;

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PreviewContent));
            OnPropertyChanged(nameof(PreviewVisibility));
            OnPropertyChanged(nameof(PreviewMinHeight));
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultAreaColumnSpan))]
    [NotifyPropertyChangedFor(nameof(PreviewContent))]
    [NotifyPropertyChangedFor(nameof(PreviewVisibility))]
    [NotifyPropertyChangedFor(nameof(PreviewMinHeight))]
    public partial bool IsPreviewVisible { get; set; }

    public int ResultAreaColumnSpan => IsPreviewVisible ? 1 : 3;

    public Control? PreviewContent
    {
        get
        {
            if (!IsPreviewVisible || PreviewSelectedItem == null)
            {
                if (_defaultPreview is not null)
                    _defaultPreview.DataContext = null;
                return null;
            }

            if (PreviewSelectedItem.Result.PreviewPanel != null)
            {
                if (_defaultPreview is not null)
                    _defaultPreview.DataContext = null;
                return PreviewSelectedItem.Result.PreviewPanel.Value;
            }

            _defaultPreview ??= new();
            _defaultPreview.DataContext = PreviewSelectedItem;
            return _defaultPreview;
        }
    }

    private const double DefaultPreviewMinHeight = 380;

    public Visibility PreviewVisibility =>
        !IsPreviewVisible || PreviewSelectedItem == null ? Visibility.Collapsed : Visibility.Visible;

    public double PreviewMaxHeight => CalculatePreviewMaxHeight(_settings.MaxResultsToShow);

    public double PreviewMinHeight => CalculatePreviewMinHeight(PreviewVisibility, PreviewMaxHeight);

    internal static double CalculatePreviewMaxHeight(int maxResultsToShow) =>
        maxResultsToShow * Const.ItemHeightSize
        + Const.ResultListMargin.Top + Const.ResultListMargin.Bottom
        - Const.PreviewMargin.Top - Const.PreviewMargin.Bottom;

    internal static double CalculatePreviewMinHeight(Visibility previewVisibility, double previewMaxHeight) =>
        previewVisibility == Visibility.Visible ? Math.Min(DefaultPreviewMinHeight, previewMaxHeight) : 0;

    private void HidePreview()
    {
        IsPreviewVisible = false;
        PreviewSelectedItem = null;
    }

    internal void TogglePreview()
    {
        if (IsPreviewVisible)
            HidePreview();
        else
            ShowInternalPreview();
    }

    private void ShowInternalPreview()
    {
        PreviewSelectedItem = _results.SelectedItem;
        IsPreviewVisible = true;
        if (PreviewSelectedItem is { Result.PreviewPanel: null })
            _ = PreviewSelectedItem.LoadPreviewImageAsync();
    }

    public void ResetPreview()
    {
        if (_settings.AlwaysPreview)
            ShowInternalPreview();
        else
            HidePreview();
    }

    #endregion

    #region Query

    public void QueryResults()
    {
        _ = QueryResultsAsync();
    }

    public void Query(bool isReQuery = false)
    {
        if (!ContextMenuSelected)
            _ = QueryResultsAsync(isReQuery);
        else
            QueryContextMenu();
    }

    private void QueryContextMenu()
    {
        if (_contextMenuItems is null || _contextMenuItems.Count == 0)
        {
            _contextMenu.Clear();
            return;
        }

        ReadOnlySpan<char> query = QueryText.AsSpan().Trim();
        List<ResultViewModel> viewModels;

        if (!query.IsEmpty)
        {
            viewModels = [];
            foreach (Result result in _contextMenuItems)
            {
                int score = _stringMatcher.FuzzySearchBest(query, result.Title, result.SubTitle);
                if (score > 0)
                    viewModels.Add(new ResultViewModel(_imageLoader, result, score: score));
            }

            viewModels = [.. viewModels.OrderByDescending(r => r.Score)];
        }
        else
        {
            viewModels = [.. _contextMenuItems.Select(r => new ResultViewModel(_imageLoader, r))];
        }

        _contextMenu.UpdateResults(viewModels);
    }

    internal async Task QueryResultsAsync(bool isReQuery = false, bool reSelect = true)
    {
        const int initialBatchWindowMs = 20;
        const int streamingFlushIntervalMs = 25;

        CancellationTokenSource currentSource = new();
        CancellationTokenSource? previousSource = Interlocked.Exchange(ref _updateSource, currentSource);
        CancelSafely(previousSource);

        CancellationToken token = currentSource.Token;
        Dispatcher? uiDispatcher = Application.Current?.Dispatcher;
        Task? allPluginsTask = null;

        try
        {
            if (token.IsCancellationRequested)
                return;

            Query? previousQuery = _lastQuery;
            bool previousWasHome = _lastQueryWasHome;
            bool isHomeQuery = string.IsNullOrWhiteSpace(QueryText);

            Query query;
            List<PluginMetadata> activePlugins;
            if (isHomeQuery)
            {
                if (string.IsNullOrEmpty(_settings.HomeQueryPluginID)
                    || _pluginManager.GetPluginById(_settings.HomeQueryPluginID) is not { Disabled: false } homePlugin)
                {
                    _lastQuery = _pluginManager.BuildQuery(string.Empty, isReQuery);
                    _lastQueryWasHome = true;
                    _lastActivePluginIds = [];
                    _ = UpdatePluginIconAsync(isHomeQuery: true, [], token);
                    _results.Clear();
                    return;
                }

                string homeKeyword = homePlugin.ActionKeywords.FirstOrDefault() ?? string.Empty;
                query = new Query
                {
                    OriginalQuery = homeKeyword,
                    Search = string.Empty,
                    ActionKeyword = homeKeyword,
                    IsReQuery = isReQuery
                };
                activePlugins = [homePlugin];
            }
            else
            {
                query = _pluginManager.BuildQuery(QueryText, isReQuery);
                IReadOnlyList<PluginMetadata> plugins = _pluginManager.ValidPluginsForQuery(query);
                activePlugins = new List<PluginMetadata>(plugins.Count);
                foreach (PluginMetadata plugin in plugins)
                {
                    if (!plugin.Disabled)
                        activePlugins.Add(plugin);
                }
            }

            _lastQuery = query;
            _lastQueryWasHome = isHomeQuery;
            _lastActivePluginIds = [.. activePlugins.Select(static p => p.ID)];

            _logger.LogDebug($"Start query with text: <{QueryText}> & ActionKeyword <{query.ActionKeyword}> and query <{query.OriginalQuery}>");

            _ = UpdatePluginIconAsync(isHomeQuery, activePlugins, token);
            _logger.LogDebug($"Valid <{activePlugins.Count}> plugins: {string.Join(" ", activePlugins.Select(x => $"<{x.Name}>"))}");

            if (activePlugins.Count == 0)
            {
                _results.Clear();
                return;
            }

            bool queryModeChanged = previousQuery is not null
                && (previousWasHome != isHomeQuery
                    || !string.Equals(previousQuery.ActionKeyword, query.ActionKeyword, StringComparison.Ordinal));

            Lock collectedLock = new();
            List<ResultViewModel> collectedResults = [];
            int hasPendingResults = 0;
            bool hasFlushedOnce = false;

            FrozenDictionary<string, int> pluginRanks = _pluginManager.GetPluginRanks();

            Task RunPluginAsync(PluginMetadata plugin) => Task.Run(async () =>
            {
                await foreach (Result result in _pluginManager.QueryForPluginAsync(plugin, query, token).ConfigureAwait(false))
                {
                    if (token.IsCancellationRequested)
                        return;

                    int finalScore = CalculateFinalScore(result, query);
                    ResultViewModel vm = new(_imageLoader, result, plugin.ID, finalScore);

                    lock (collectedLock)
                    {
                        collectedResults.Add(vm);
                    }

                    Volatile.Write(ref hasPendingResults, 1);
                }
            }, token);

            if (activePlugins.Count == 1)
            {
                allPluginsTask = RunPluginAsync(activePlugins[0]);
            }
            else
            {
                Task[] pluginTasks = new Task[activePlugins.Count];
                for (int i = 0; i < activePlugins.Count; i++)
                    pluginTasks[i] = RunPluginAsync(activePlugins[i]);
                allPluginsTask = Task.WhenAll(pluginTasks);
            }

            if (!allPluginsTask.IsCompleted)
            {
                using CancellationTokenSource delayCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                try
                {
                    Task completed = await Task.WhenAny(allPluginsTask, Task.Delay(initialBatchWindowMs, delayCts.Token)).ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                        return;

                    if (completed != allPluginsTask)
                    {
                        if (Volatile.Read(ref hasPendingResults) != 0)
                        {
                            await FlushSnapshotAsync().ConfigureAwait(false);
                        }
                        else if (queryModeChanged)
                        {
                            await RunOnUiAsync(() =>
                            {
                                if (!token.IsCancellationRequested)
                                    _results.Clear();
                            }).ConfigureAwait(false);
                        }

                        while (!allPluginsTask.IsCompleted && !token.IsCancellationRequested)
                        {
                            await Task.WhenAny(allPluginsTask, Task.Delay(streamingFlushIntervalMs, delayCts.Token)).ConfigureAwait(false);
                            if (token.IsCancellationRequested)
                                return;

                            if (!allPluginsTask.IsCompleted && Volatile.Read(ref hasPendingResults) != 0)
                                await FlushSnapshotAsync().ConfigureAwait(false);
                        }
                    }
                }
                finally
                {
                    await delayCts.CancelAsync().ConfigureAwait(false);
                }
            }

            await allPluginsTask.ConfigureAwait(false);
            if (!token.IsCancellationRequested)
                await FlushSnapshotAsync().ConfigureAwait(false);

            async Task FlushSnapshotAsync()
            {
                if (Interlocked.Exchange(ref hasPendingResults, 0) == 0 && hasFlushedOnce)
                    return;

                ResultViewModel[] snapshot;
                lock (collectedLock)
                {
                    if (collectedResults.Count == 0 && hasFlushedOnce)
                        return;

                    snapshot = [.. collectedResults];
                }

                if (snapshot.Length > 1)
                    SortResultsDescendingStable(snapshot, pluginRanks);

                if (token.IsCancellationRequested)
                    return;

                bool isFirstFlush = !hasFlushedOnce;
                hasFlushedOnce = true;

                await RunOnUiAsync(() =>
                {
                    if (token.IsCancellationRequested)
                        return;

                    bool effectiveReselect = reSelect && (isFirstFlush || _results.SelectedIndex <= 0);
                    _results.UpdateResults(snapshot, effectiveReselect);
                }).ConfigureAwait(false);
            }

            Task RunOnUiAsync(Action action)
            {
                if (uiDispatcher is not null && !uiDispatcher.CheckAccess())
                    return uiDispatcher.InvokeAsync(action).Task;

                action();
                return Task.CompletedTask;
            }
        }
        catch (OperationCanceledException)
        {
            // Query was superseded by a newer query
        }
        finally
        {
            Interlocked.CompareExchange(ref _updateSource, null, currentSource);
            if (allPluginsTask is not null && !allPluginsTask.IsCompleted)
            {
                _ = allPluginsTask.ContinueWith(
                    static (_, state) => ((CancellationTokenSource)state!).Dispose(),
                    currentSource,
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
            else
            {
                currentSource.Dispose();
            }
        }
    }

    private void CancelSafely(CancellationTokenSource? source)
    {
        if (source is null)
            return;

        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (AggregateException ex)
        {
            _logger.LogError(ex, $"Error in query cancellation callback");
        }
    }

    private async Task UpdatePluginIconAsync(bool isHomeQuery, IReadOnlyList<PluginMetadata> plugins, CancellationToken token)
    {
        if (isHomeQuery || plugins.Count != 1)
        {
            _lastPluginIconPath = null;
            PluginIconSource = null;
            return;
        }

        PluginMetadata plugin = plugins[0];
        if (plugin.Icon is { } lazyIcon)
        {
            _lastPluginIconPath = null;
            try
            {
                PluginIconSource = lazyIcon.Value;
            }
            catch (Exception ex)
            {
                PluginIconSource = null;
                _logger.LogError(ex, $"Failed to load plugin icon for '{plugin.Name}'");
            }
            return;
        }

        string? iconPath = plugin.IcoPath;
        if (string.IsNullOrEmpty(iconPath))
        {
            _lastPluginIconPath = null;
            PluginIconSource = null;
            return;
        }

        if (string.Equals(_lastPluginIconPath, iconPath, StringComparison.OrdinalIgnoreCase) && PluginIconSource is not null)
            return;

        _lastPluginIconPath = iconPath;
        PluginIconSource = null;

        try
        {
            ImageSource icon = await _imageLoader.LoadAsync(iconPath);
            if (!token.IsCancellationRequested && string.Equals(_lastPluginIconPath, iconPath, StringComparison.OrdinalIgnoreCase))
                PluginIconSource = icon;
        }
        catch (Exception ex)
        {
            if (string.Equals(_lastPluginIconPath, iconPath, StringComparison.OrdinalIgnoreCase))
            {
                _lastPluginIconPath = null;
                PluginIconSource = null;
            }
            _logger.LogError(ex, $"Failed to load plugin icon '{iconPath}'");
        }
    }

    private static void SortResultsDescendingStable(ResultViewModel[] items, FrozenDictionary<string, int> pluginRanks)
    {
        int count = items.Length;
        if (count > ushort.MaxValue)
        {
            ResultViewModel[] sorted =
            [
                .. items
                    .OrderBy(item => item.PluginID is not null ? pluginRanks.GetValueOrDefault(item.PluginID, int.MaxValue) : int.MaxValue)
                    .ThenByDescending(static item => item.Score)
            ];
            Array.Copy(sorted, items, count);
            return;
        }

        ulong[] keys = ArrayPool<ulong>.Shared.Rent(count);
        try
        {
            for (int i = 0; i < count; i++)
            {
                ResultViewModel item = items[i];
                int rank = item.PluginID is not null
                    ? pluginRanks.GetValueOrDefault(item.PluginID, ushort.MaxValue)
                    : ushort.MaxValue;
                uint clampedRank = (uint)Math.Clamp(rank, 0, ushort.MaxValue);
                // Pack [16-bit plugin rank asc][32-bit inverted score asc][16-bit original index asc]
                uint invertedScore = unchecked((uint)int.MaxValue - (uint)item.Score);
                keys[i] = ((ulong)clampedRank << 48) | ((ulong)invertedScore << 16) | (uint)i;
            }

            Array.Sort(keys, items, 0, count);
        }
        finally
        {
            ArrayPool<ulong>.Shared.Return(keys);
        }
    }

    internal int CalculateFinalScore(Result result, Query query)
    {
        int selectedCount = result.AddSelectedCount
            ? _userSelectedRecord.GetSelectedCount(result, query)
            : 0;

        long total = (long)result.Score + selectedCount;
        return (int)Math.Clamp(total, int.MinValue, Result.MaxScore);
    }

    public bool IsPluginActiveInCurrentQuery(string pluginId)
    {
        string[] active = _lastActivePluginIds;
        for (int i = 0; i < active.Length; i++)
        {
            if (string.Equals(active[i], pluginId, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    public bool ContextMenuSelected => SelectedResults == _contextMenu;

    #endregion

    #region Public Methods

    public void Show()
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.InvokeAsync(Show);
            return;
        }

        // Position and reset preview before making window visible to avoid visual flicker
        BeforeShow?.Invoke();
        ResetPreview();

        // Update WPF properties
        MainWindowVisibility = Visibility.Visible;
        MainWindowVisibilityStatus = true;

        if (_selectAllOnNextShow)
        {
            _selectAllOnNextShow = false;
            SelectAllQueryRequested?.Invoke();
        }
    }

    public void Hide()
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.InvokeAsync(Hide);
            return;
        }

        MainWindowVisibilityStatus = false;
        MainWindowVisibility = Visibility.Collapsed;

        if (ContextMenuSelected)
            SelectedResults = _results;

        switch (_settings.LastQueryMode)
        {
            case LastQueryMode.Empty:
                _selectAllOnNextShow = false;
                ChangeQueryText(string.Empty);
                break;
            case LastQueryMode.Preserved:
                _selectAllOnNextShow = false;
                break;
            case LastQueryMode.Selected:
                _selectAllOnNextShow = true;
                break;
            case LastQueryMode.ActionKeywordPreserved:
            case LastQueryMode.ActionKeywordSelected:
                var newQuery = _lastQuery?.ActionKeyword;

                if (!string.IsNullOrEmpty(newQuery))
                    newQuery += " ";
                ChangeQueryText(newQuery ?? string.Empty);

                _selectAllOnNextShow = _settings.LastQueryMode == LastQueryMode.ActionKeywordSelected;
                break;
        }
    }

    /// <summary>
    /// Save user selected records
    /// </summary>
    public bool TrySave()
    {
        return _userSelectedRecordStorage.TrySave();
    }

    #endregion

    private bool _disposed = false;
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;

            _settings.PropertyChanged -= OnSettingsPropertyChanged;
            _results.Dispose();
            _contextMenu.Dispose();

            CancellationTokenSource? activeSource = Interlocked.Exchange(ref _updateSource, null);
            CancelSafely(activeSource);
        }
    }
}

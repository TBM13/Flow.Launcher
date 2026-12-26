using System.Runtime.CompilerServices;
using System.Windows;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;
using Flow.Launcher.Tests.TestUtilities;
using Flow.Launcher.ViewModel;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flow.Launcher.Tests.ViewModel;

public class MainViewModelTests
{
    private sealed class ContextMenuTestPlugin(
        Func<Query, IEnumerable<Result>> onQuery,
        Func<Result, ActionContext, IEnumerable<ContextMenuItem>>? onContextMenu = null) : IPlugin, IContextMenu
    {
        public ValueTask InitAsync(PluginInitContext context) => ValueTask.CompletedTask;

        public async IAsyncEnumerable<Result> QueryAsync(
            Query query,
            [EnumeratorCancellation] CancellationToken token)
        {
            foreach (Result r in onQuery(query))
            {
                token.ThrowIfCancellationRequested();
                yield return r;
            }
        }

        public IEnumerable<ContextMenuItem> LoadContextMenus(Result selectedResult, ActionContext context)
        {
            return onContextMenu is null ? [] : onContextMenu(selectedResult, context);
        }
    }

    private static async Task<(MainViewModel Vm, FakeSettingsAPI Settings, TestFactory.InMemoryStorage<UserSelectedRecord> Storage, List<string> Copied)> CreateViewModelAsync(
        params PluginMetadata[] plugins)
    {
        FakeSettingsAPI settings = new();
        FakeImageLoader imageLoader = new();
        TestFactory.InMemoryStorage<UserSelectedRecord> storage = new();
        List<string> copied = [];

        PluginManager pluginManager = new(NullLoggerFactory.Instance, [.. plugins]);
        await pluginManager.InitializePluginsAsync();

        MainViewModel vm = new(
            NullLoggerFactory.Instance,
            settings,
            pluginManager,
            imageLoader,
            storage,
            text => copied.Add(text));

        return (vm, settings, storage, copied);
    }

    [Fact]
    public async Task QueryResultsAsync_SortsStrictlyByPluginPriorityThenScoreAndSelectedCount()
    {
        PluginMetadata firstPlugin = TestFactory.CreateMetadata(
            id: "p-first",
            name: "First",
            globalQueryEnabled: true,
            priority: 1,
            plugin: new ContextMenuTestPlugin(_ =>
            [
                new Result { Title = "FirstLow", Score = 10 },
                new Result { Title = "FirstHigh", Score = 25 }
            ]));

        PluginMetadata secondPlugin = TestFactory.CreateMetadata(
            id: "p-second",
            name: "Second",
            globalQueryEnabled: true,
            priority: 0,
            plugin: new ContextMenuTestPlugin(_ => [new Result { Title = "SecondPerfect", Score = 1000 }]));

        PluginMetadata lowPlugin = TestFactory.CreateMetadata(
            id: "p-low",
            name: "Low",
            globalQueryEnabled: true,
            priority: -1,
            plugin: new ContextMenuTestPlugin(_ => [new Result { Title = "LowPerfect", Score = 5000 }]));

        var (vm, _, _, _) = await CreateViewModelAsync(lowPlugin, secondPlugin, firstPlugin);
        using var scope = vm;

        vm.QueryText = "test";
        await vm.QueryResultsAsync();

        Assert.Equal(
            ["FirstHigh", "FirstLow", "SecondPerfect", "LowPerfect"],
            vm.Results.Results.Select(static r => r.Result.Title));
    }

    [Fact]
    public async Task QueryResultsAsync_InterleavesEqualPriorityPluginsByScore()
    {
        PluginMetadata pluginA = TestFactory.CreateMetadata(
            id: "p-a",
            name: "PluginA",
            globalQueryEnabled: true,
            plugin: new ContextMenuTestPlugin(_ =>
            [
                new Result { Title = "ALow", Score = 10 },
                new Result { Title = "AHigh", Score = 100 }
            ]));

        PluginMetadata pluginB = TestFactory.CreateMetadata(
            id: "p-b",
            name: "PluginB",
            globalQueryEnabled: true,
            plugin: new ContextMenuTestPlugin(_ => [new Result { Title = "BMid", Score = 50 }]));

        var (vm, _, _, _) = await CreateViewModelAsync(pluginA, pluginB);
        using var scope = vm;

        vm.QueryText = "test";
        await vm.QueryResultsAsync();

        Assert.Equal(
            ["AHigh", "BMid", "ALow"],
            vm.Results.Results.Select(static r => r.Result.Title));
    }

    [Fact]
    public async Task Backspace_RemovesLastPathSegmentAndPreservesActionKeyword()
    {
        PluginMetadata explorer = TestFactory.CreateMetadata(
            id: "p-exp",
            name: "Explorer",
            actionKeywords: ["exp"],
            plugin: new ContextMenuTestPlugin(_ => []));

        var (vm, _, _, _) = await CreateViewModelAsync(explorer);
        using var scope = vm;

        vm.QueryText = @"exp C:\Users\Alice\Documents\";
        await vm.QueryResultsAsync();

        vm.Backspace();
        Assert.Equal(@"exp C:\Users\Alice\", vm.QueryText);
    }

    [Fact]
    public async Task AutocompleteQuery_HandlesPrependActionKeywordTrueAndFalse()
    {
        PluginMetadata plugin = TestFactory.CreateMetadata(
            id: "p1",
            name: "Settings",
            actionKeywords: ["cfg"],
            plugin: new ContextMenuTestPlugin(_ =>
            [
                new Result { Title = "Display", AutocompleteText = (true, "System/Display/") },
                new Result { Title = "Raw", AutocompleteText = (false, "raw query") }
            ]));

        var (vm, _, _, _) = await CreateViewModelAsync(plugin);
        using var scope = vm;

        vm.QueryText = "cfg disp";
        await vm.QueryResultsAsync();

        vm.AutocompleteQuery();
        Assert.Equal("cfg System/Display/", vm.QueryText);
    }

    [Fact]
    public async Task ContextMenu_ForwardsClickPositionAndExecutesWithoutMutatingQueryOrRanking()
    {
        Point? capturedLoadPosition = null;
        Point? capturedActionPosition = null;

        PluginMetadata plugin = TestFactory.CreateMetadata(
            id: "p1",
            name: "Files",
            globalQueryEnabled: true,
            plugin: new ContextMenuTestPlugin(
                _ => [new Result { Title = "Report.pdf", SubTitle = @"C:\Report.pdf" }],
                (_, ctx) =>
                {
                    capturedLoadPosition = ctx.ResultPosition;
                    return
                    [
                        new ContextMenuItem
                        {
                            Header = "Keep Open",
                            Action = c =>
                            {
                                capturedActionPosition = c.ResultPosition;
                                return false;
                            }
                        },
                        new ContextMenuItem
                        {
                            Header = "Hide Window",
                            Action = _ => true
                        }
                    ];
                }));

        var (vm, _, storage, _) = await CreateViewModelAsync(plugin);
        using var scope = vm;

        vm.Show();
        vm.QueryText = "report";
        await vm.QueryResultsAsync();

        ResultViewModel selected = Assert.Single(vm.Results.Results);
        selected.GetScreenCenterPoint = () => new Point(100, 200);

        // Keyboard trigger uses result center point
        using ContextMenuSession kbSession = await vm.GetContextMenuSessionAsync(
            selected, positionOverride: null, showExtended: false, TestContext.Current.CancellationToken);
        Assert.Equal(new Point(100, 200), capturedLoadPosition);
        Assert.Equal(2, kbSession.Items.Count);
        Assert.Equal("report", vm.QueryText);

        // Right-click trigger forwards explicit click point
        Point clickPoint = new(450, 320);
        using ContextMenuSession clickSession = await vm.GetContextMenuSessionAsync(
            selected, positionOverride: clickPoint, showExtended: false, TestContext.Current.CancellationToken);
        Assert.Equal(clickPoint, capturedLoadPosition);

        // Action returning false keeps window visible and passes click point
        await vm.ExecuteContextMenuItemAsync(clickSession.Items[0], selected, clickPoint);
        Assert.Equal(clickPoint, capturedActionPosition);
        Assert.True(vm.MainWindowVisibilityStatus);

        // Action returning true hides window without recording selection ranking
        await vm.ExecuteContextMenuItemAsync(clickSession.Items[1], selected, clickPoint);
        Assert.False(vm.MainWindowVisibilityStatus);
        Assert.Equal(0, storage.Data.GetSelectedCount(selected.Result, TestFactory.CreateQuery("report")));
    }

    [Fact]
    public async Task HideAndShow_RespectLastQueryModesAndEvents()
    {
        var (vm, settings, _, _) = await CreateViewModelAsync();
        using var scope = vm;

        int selectAllCount = 0;
        vm.SelectAllQueryRequested += () => selectAllCount++;

        settings.LastQueryMode = LastQueryMode.Selected;
        vm.QueryText = "hello";
        vm.Hide();
        Assert.Equal("hello", vm.QueryText);
        Assert.False(vm.MainWindowVisibilityStatus);
        Assert.Equal(Visibility.Collapsed, vm.MainWindowVisibility);

        vm.Show();
        Assert.True(vm.MainWindowVisibilityStatus);
        Assert.Equal(Visibility.Visible, vm.MainWindowVisibility);
        Assert.Equal(1, selectAllCount);

        // Second show after Preserved mode does not request select-all
        settings.LastQueryMode = LastQueryMode.Preserved;
        vm.Hide();
        vm.Show();
        Assert.Equal(1, selectAllCount);

        // Empty mode clears query on Hide
        settings.LastQueryMode = LastQueryMode.Empty;
        vm.Hide();
        Assert.Equal(string.Empty, vm.QueryText);
    }

    [Fact]
    public async Task WindowWidth_MaxResults_Preview_AndCopyAlternative_BehaveCorrectly()
    {
        PluginMetadata plugin = TestFactory.CreateMetadata(
            id: "p1",
            name: "CopyPlugin",
            globalQueryEnabled: true,
            plugin: new ContextMenuTestPlugin(_ => [new Result { Title = "Item", CopyText = "copied-value" }]));

        var (vm, settings, _, copied) = await CreateViewModelAsync(plugin);
        using var scope = vm;

        vm.Show();
        vm.MainWindowLeft = 200;
        settings.WindowWidth = 450;
        vm.DecreaseWidth();
        Assert.Equal(400, vm.MainWindowWidth);
        Assert.Equal(225, vm.MainWindowLeft); // Clamped delta of 50 shifted left by 25

        vm.IncreaseWidth();
        Assert.Equal(500, vm.MainWindowWidth);
        Assert.Equal(175, vm.MainWindowLeft);

        settings.MaxResultsToShow = 2;
        vm.DecreaseMaxResult();
        Assert.Equal(2, settings.MaxResultsToShow);

        settings.MaxResultsToShow = 17;
        vm.IncreaseMaxResult();
        Assert.Equal(17, settings.MaxResultsToShow);

        // Preview does not track selection while hidden, and syncs immediately when toggled open
        vm.QueryText = "item";
        await vm.QueryResultsAsync();
        Assert.False(vm.IsPreviewVisible);
        Assert.Equal(3, vm.ResultAreaColumnSpan);
        Assert.Null(vm.PreviewSelectedItem);

        vm.TogglePreview();
        Assert.True(vm.IsPreviewVisible);
        Assert.Equal(1, vm.ResultAreaColumnSpan);
        Assert.Same(vm.Results.SelectedItem, vm.PreviewSelectedItem);

        vm.CopyAlternative();
        Assert.Equal(["copied-value"], copied);
    }

    [Fact]
    public async Task QueryResultsAsync_SortsNegativeAndPositiveScoresStablyWithinPluginPriority()
    {
        PluginMetadata firstPlugin = TestFactory.CreateMetadata(
            id: "p-first",
            name: "First",
            globalQueryEnabled: true,
            priority: 2,
            plugin: new ContextMenuTestPlugin(_ => [new Result { Title = "First", Score = -5 }]));

        PluginMetadata secondPlugin = TestFactory.CreateMetadata(
            id: "p-second",
            name: "Second",
            globalQueryEnabled: true,
            priority: 1,
            plugin: new ContextMenuTestPlugin(_ =>
            [
                new Result { Title = "SecondFirst", Score = 10 },
                new Result { Title = "SecondSecond", Score = 10 },
                new Result { Title = "SecondHigh", Score = 50 }
            ]));

        var (vm, _, _, _) = await CreateViewModelAsync(secondPlugin, firstPlugin);
        using var scope = vm;

        vm.QueryText = "q";
        await vm.QueryResultsAsync();

        Assert.Equal(
            ["First", "SecondHigh", "SecondFirst", "SecondSecond"],
            vm.Results.Results.Select(static r => r.Result.Title));
    }

    [Fact]
    public async Task OpenResultAsync_OnlyRecordsSelectionWhenActionReturnsTrue()
    {
        Result navResult = new() { Title = "Folder", Action = _ => false };
        Result openResult = new() { Title = "App", Action = _ => true };

        PluginMetadata plugin = TestFactory.CreateMetadata(
            id: "p-rec",
            name: "RecPlugin",
            actionKeywords: ["rec"],
            plugin: new ContextMenuTestPlugin(_ => [navResult, openResult]));

        var (vm, _, storage, _) = await CreateViewModelAsync(plugin);
        using var scope = vm;

        vm.QueryText = "rec f";
        await vm.QueryResultsAsync();

        Query executedQuery = TestFactory.CreateQuery("f", actionKeyword: "rec");

        // Selecting a navigating result (returns false) must not increment selected count
        vm.Results.SelectedItem = vm.Results.Results.Single(r => r.Result.Title == "Folder");
        await vm.OpenResultAsync();
        Assert.Equal(0, storage.Data.GetSelectedCount(navResult, executedQuery));

        // Selecting a regular action result (returns true) must increment selected count
        vm.Results.SelectedItem = vm.Results.Results.Single(r => r.Result.Title == "App");
        await vm.OpenResultAsync();
        Assert.True(storage.Data.GetSelectedCount(openResult, executedQuery) > 0);
    }

    [Fact]
    public async Task QueryResultsAsync_EmptyQuery_RoutesOnlyToConfiguredHomeQueryPlugin()
    {
        Query? capturedKeywordQuery = null;
        Query? capturedGlobalQuery = null;

        PluginMetadata keywordPlugin = TestFactory.CreateMetadata(
            id: "p-kw",
            name: "KeywordPlugin",
            actionKeywords: ["cfg"],
            globalQueryEnabled: true,
            plugin: new ContextMenuTestPlugin(q =>
            {
                capturedKeywordQuery = q;
                return [new Result { Title = "Root Page" }];
            }));

        PluginMetadata globalOnlyPlugin = TestFactory.CreateMetadata(
            id: "p-global",
            name: "GlobalPlugin",
            actionKeywords: [],
            globalQueryEnabled: true,
            plugin: new ContextMenuTestPlugin(q =>
            {
                capturedGlobalQuery = q;
                return [new Result { Title = "Global Result" }];
            }));

        var (vm, settings, _, _) = await CreateViewModelAsync(keywordPlugin, globalOnlyPlugin);
        using var scope = vm;

        // No home query plugin selected -> empty results
        vm.QueryText = string.Empty;
        await vm.QueryResultsAsync();
        Assert.Empty(vm.Results.Results);
        Assert.Null(capturedKeywordQuery);
        Assert.Null(capturedGlobalQuery);

        // Plugin with non-global keyword -> queried as if triggered with that keyword only
        settings.HomeQueryPluginID = keywordPlugin.ID;
        await vm.QueryResultsAsync();
        Assert.NotNull(capturedKeywordQuery);
        Assert.Equal("cfg", capturedKeywordQuery.ActionKeyword);
        Assert.Equal("cfg", capturedKeywordQuery.OriginalQuery);
        Assert.Equal(string.Empty, capturedKeywordQuery.Search);
        Assert.Equal("Root Page", Assert.Single(vm.Results.Results).Result.Title);
        Assert.Null(capturedGlobalQuery);

        // Disabled home query plugin -> empty results
        keywordPlugin.Disabled = true;
        capturedKeywordQuery = null;
        await vm.QueryResultsAsync();
        Assert.Empty(vm.Results.Results);
        Assert.Null(capturedKeywordQuery);

        // Global-only plugin -> queried with empty action keyword and search
        settings.HomeQueryPluginID = globalOnlyPlugin.ID;
        await vm.QueryResultsAsync();
        Assert.NotNull(capturedGlobalQuery);
        Assert.Equal(string.Empty, capturedGlobalQuery.ActionKeyword);
        Assert.Equal(string.Empty, capturedGlobalQuery.OriginalQuery);
        Assert.Equal(string.Empty, capturedGlobalQuery.Search);
        Assert.Equal("Global Result", Assert.Single(vm.Results.Results).Result.Title);
    }
}

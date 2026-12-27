using System.Runtime.CompilerServices;
using System.Windows;
using PowerLauncher.Core.Plugin;
using PowerLauncher.Core.UserSettings;
using PowerLauncher.PluginSDK;
using PowerLauncher.PluginSDK.Plugins;
using PowerLauncher.PluginSDK.Plugins.Interfaces;
using PowerLauncher.Tests.TestUtilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace PowerLauncher.Tests.Core.Plugin;

public class PluginManagerTests
{
    private static PluginMetadata CreateMetadata(
        string id,
        string name,
        IPlugin plugin,
        List<string>? actionKeywords = null,
        bool globalQueryEnabled = false,
        bool disabled = false,
        int priority = 0)
    {
        return new PluginMetadata
        {
            ID = id,
            Name = name,
            Author = "Test",
            Version = "1.0.0",
            Description = "Test plugin",
            ActionKeywords = actionKeywords ?? [],
            GlobalQueryEnabled = globalQueryEnabled,
            Plugin = plugin,
            IcoPath = "test.png",
            Disabled = disabled,
            Priority = priority,
        };
    }

    [Fact]
    public async Task InitializePluginsAsync_MarksSucceededAndDisablesFailedPlugins()
    {
        TestPlugin goodPlugin = new();
        TestPlugin badPlugin = new() { ThrowOnInit = true };

        PluginMetadata goodMeta = CreateMetadata("good", "Good Plugin", goodPlugin, ["g"]);
        PluginMetadata badMeta = CreateMetadata("bad", "Bad Plugin", badPlugin, ["b"]);

        PluginsSettings settings = new();
        await using PluginManager manager = new(NullLoggerFactory.Instance, [goodMeta, badMeta]);
        manager.LoadPlugins(settings);

        await manager.InitializePluginsAsync();

        Assert.Equal(2, manager.GetAllLoadedPlugins().Count);
        IReadOnlyList<PluginMetadata> succeeded = manager.GetAllInitializedPlugins(includeFailed: false);
        IReadOnlyList<PluginMetadata> allInit = manager.GetAllInitializedPlugins(includeFailed: true);

        Assert.Single(succeeded);
        Assert.Equal("good", succeeded[0].ID);
        Assert.Equal(2, allInit.Count);

        Assert.False(goodMeta.Disabled);
        Assert.True(badMeta.Disabled);
        Assert.True(settings.GetPluginSettings("bad")!.Disabled);
    }

    [Fact]
    public async Task InitializePluginsAsync_WithServices_WiresGroupedAPIsAndNotifiesOnFailure()
    {
        PluginInitContext? capturedContext = null;
        TestFactory.StubPlugin goodPlugin = new()
        {
            OnInit = ctx =>
            {
                capturedContext = ctx;
                return ValueTask.CompletedTask;
            }
        };
        TestPlugin badPlugin = new() { ThrowOnInit = true };

        PluginMetadata goodMeta = CreateMetadata("good", "Good Plugin", goodPlugin, ["g"]);
        PluginMetadata badMeta = CreateMetadata("bad", "Bad Plugin", badPlugin, ["b"]);

        FakeNotificationAPI notifications = new();
        FakeLauncherAPI launcher = new();
        PluginContextServices services = TestFactory.CreateContextServices(
            launcher: launcher,
            notifications: notifications);

        await using PluginManager manager = new(NullLoggerFactory.Instance, [goodMeta, badMeta]);
        manager.LoadPlugins(new PluginsSettings());
        await manager.InitializePluginsAsync(services);

        Assert.NotNull(capturedContext);
        Assert.Same(launcher, capturedContext.Launcher);
        Assert.Same(notifications, capturedContext.Notifications);
        Assert.Same(services.Clipboard, capturedContext.Clipboard);
        Assert.Same(services.Storage, capturedContext.Storage);
        Assert.Same(services.Hotkeys, capturedContext.Hotkeys);
        Assert.Same(services.Plugins, capturedContext.Plugins);
        Assert.Same(services.ImageLoader, capturedContext.ImageLoader);
        Assert.Same(services.StringMatcher, capturedContext.StringMatcher);

        Assert.Single(notifications.Messages);
        Assert.Equal("Fail to Init Plugins", notifications.Messages[0].Title);
        Assert.Contains("Bad Plugin", notifications.Messages[0].SubTitle);
    }

    [Fact]
    public async Task QueryForPluginAsync_BeforeInitialization_ReturnsPlaceholder()
    {
        TestPlugin plugin = new();
        PluginMetadata meta = CreateMetadata("p1", "Pending Plugin", plugin);
        await using PluginManager manager = new(NullLoggerFactory.Instance, [meta]);

        Query normalQuery = manager.BuildQuery("hello", isReQuery: false);
        List<Result> normalResults = await CollectAsync(
            manager.QueryForPluginAsync(meta, normalQuery, TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken);

        Assert.Single(normalResults);
        Assert.Equal("Pending Plugin: This plugin is still initializing...", normalResults[0].Title);
    }

    [Fact]
    public async Task QueryForPluginAsync_StreamsResultsIncrementallyWithoutBuffering()
    {
        TaskCompletionSource releaseSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StreamingTestPlugin plugin = new((_, token) => StreamResults(token));

        async IAsyncEnumerable<Result> StreamResults([EnumeratorCancellation] CancellationToken token)
        {
            yield return new Result { Title = "First" };
            await releaseSecond.Task.WaitAsync(token);
            yield return new Result { Title = "Second" };
        }

        PluginMetadata meta = CreateMetadata("stream", "Streaming Plugin", plugin);
        await using PluginManager manager = new(NullLoggerFactory.Instance, [meta]);
        await manager.InitializePluginsAsync();

        Query query = manager.BuildQuery("test", isReQuery: false);
        await using IAsyncEnumerator<Result> enumerator = manager
            .QueryForPluginAsync(meta, query, TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal("First", enumerator.Current.Title);

        ValueTask<bool> secondMove = enumerator.MoveNextAsync();
        Assert.False(secondMove.IsCompleted);

        releaseSecond.SetResult();
        Assert.True(await secondMove);
        Assert.Equal("Second", enumerator.Current.Title);
        Assert.False(await enumerator.MoveNextAsync());
    }

    [Fact]
    public async Task QueryForPluginAsync_HandlesMidStreamException()
    {
        StreamingTestPlugin plugin = new((_, _) => ThrowMidStream());

        static async IAsyncEnumerable<Result> ThrowMidStream()
        {
            yield return new Result { Title = "Partial" };
            await Task.Yield();
            throw new InvalidOperationException("Boom");
        }

        PluginMetadata meta = CreateMetadata("err", "Error Plugin", plugin);
        await using PluginManager manager = new(NullLoggerFactory.Instance, [meta]);
        await manager.InitializePluginsAsync();

        Query normalQuery = manager.BuildQuery("test", isReQuery: false);
        List<Result> normalResults = await CollectAsync(
            manager.QueryForPluginAsync(meta, normalQuery, TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken);

        Assert.Equal(2, normalResults.Count);
        Assert.Equal("Partial", normalResults[0].Title);
        Assert.Equal("Error Plugin: Failed to respond!", normalResults[1].Title);
    }

    [Fact]
    public async Task QueryForPluginAsync_HonorsCancellationMidStream()
    {
        TaskCompletionSource waitForever = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StreamingTestPlugin plugin = new((_, token) => StreamWithCancel(token));

        async IAsyncEnumerable<Result> StreamWithCancel([EnumeratorCancellation] CancellationToken token)
        {
            yield return new Result { Title = "First" };
            await waitForever.Task.WaitAsync(token);
            yield return new Result { Title = "ShouldNotAppear" };
        }

        PluginMetadata meta = CreateMetadata("cancel", "Cancel Plugin", plugin);
        await using PluginManager manager = new(NullLoggerFactory.Instance, [meta]);
        await manager.InitializePluginsAsync();

        using CancellationTokenSource cts = new();
        Query query = manager.BuildQuery("test", isReQuery: false);
        List<Result> collected = [];

        await foreach (Result result in manager.QueryForPluginAsync(meta, query, cts.Token))
        {
            collected.Add(result);
            cts.Cancel();
        }

        Assert.Single(collected);
        Assert.Equal("First", collected[0].Title);
    }

    [Fact]
    public async Task ActionKeywords_BuildQueryRoutingAndMutationsWorkCorrectly()
    {
        PluginMetadata globalMeta = CreateMetadata("global", "Global", new TestPlugin(), [], globalQueryEnabled: true);
        PluginMetadata symbolMeta = CreateMetadata("sys", "Sys", new TestPlugin(), [">"]);
        PluginMetadata wildcardMeta = CreateMetadata("star", "Star", new TestPlugin(), ["*"]);
        PluginMetadata kwMeta = CreateMetadata("kill", "Kill", new TestPlugin(), ["kill"]);

        PluginsSettings settings = new();
        await using PluginManager manager = new(NullLoggerFactory.Instance, [globalMeta, symbolMeta, wildcardMeta, kwMeta]);
        manager.LoadPlugins(settings);
        await manager.InitializePluginsAsync();

        Query globalQuery = manager.BuildQuery("notepad", isReQuery: false);
        Assert.Equal(string.Empty, globalQuery.ActionKeyword);
        Assert.Equal("notepad", globalQuery.Search);
        Assert.Single(manager.ValidPluginsForQuery(globalQuery));
        Assert.Equal("global", manager.ValidPluginsForQuery(globalQuery)[0].ID);

        Query symbolQuery = manager.BuildQuery(">shut", isReQuery: false);
        Assert.Equal(">", symbolQuery.ActionKeyword);
        Assert.Equal("shut", symbolQuery.Search);
        Assert.Single(manager.ValidPluginsForQuery(symbolQuery));
        Assert.Equal("sys", manager.ValidPluginsForQuery(symbolQuery)[0].ID);

        // '*' is now a normal, un-reserved action keyword
        Assert.True(manager.ActionKeywordRegistered("*"));
        Assert.Same(wildcardMeta, manager.GetPluginForActionKeyword("*"));
        Query starQuery = manager.BuildQuery("* foo", isReQuery: false);
        Assert.Equal("*", starQuery.ActionKeyword);
        Assert.Equal("foo", starQuery.Search);
        Assert.Same(wildcardMeta, Assert.Single(manager.ValidPluginsForQuery(starQuery)));

        manager.AddActionKeyword("kill", "pk");
        Assert.True(manager.ActionKeywordRegistered("pk"));
        Assert.Contains("pk", kwMeta.ActionKeywords);
        Assert.Contains("pk", settings.GetPluginSettings("kill")!.ActionKeywords);
        Assert.DoesNotContain("pk", settings.GetPluginSettings("kill")!.DefaultActionKeywords);

        Query addedKeywordQuery = manager.BuildQuery("pk chrome", isReQuery: false);
        Assert.Equal("pk", addedKeywordQuery.ActionKeyword);
        Assert.Equal("chrome", addedKeywordQuery.Search);
        Assert.Equal("kill", manager.ValidPluginsForQuery(addedKeywordQuery)[0].ID);

        manager.RemoveActionKeyword("kill", "pk");
        Assert.False(manager.ActionKeywordRegistered("pk"));
        Assert.DoesNotContain("pk", kwMeta.ActionKeywords);
        Assert.DoesNotContain("pk", settings.GetPluginSettings("kill")!.ActionKeywords);

        manager.SetGlobalQueryEnabled("kill", true);
        Assert.True(kwMeta.GlobalQueryEnabled);
        Assert.True(settings.GetPluginSettings("kill")!.GlobalQueryEnabled);
        Assert.False(settings.GetPluginSettings("kill")!.DefaultGlobalQueryEnabled);
        Assert.Equal(["global", "kill"], manager.ValidPluginsForQuery(globalQuery).Select(static p => p.ID));

        manager.SetGlobalQueryEnabled("kill", false);
        Assert.False(kwMeta.GlobalQueryEnabled);
        Assert.False(settings.GetPluginSettings("kill")!.GlobalQueryEnabled);
        Assert.Equal(["global"], manager.ValidPluginsForQuery(globalQuery).Select(static p => p.ID));
    }

    [Fact]
    public void UpdatePluginSettings_PreservesGlobalOnlyAndFallsBackWhenBothEmpty()
    {
        PluginMetadata globalOnly = CreateMetadata("g", "GlobalOnly", new TestPlugin(), [], globalQueryEnabled: true);
        PluginMetadata withDefaultKw = CreateMetadata("k", "WithKw", new TestPlugin(), ["kw"], globalQueryEnabled: false);
        PluginMetadata nonQuery = CreateMetadata("n", "NonQuery", new TestPlugin(), [], globalQueryEnabled: false);

        PluginsSettings settings = new()
        {
            Plugins =
            {
                ["g"] = new PowerLauncher.Core.UserSettings.Plugin
                {
                    ID = "g",
                    Name = "GlobalOnly",
                    Version = "1.0.0",
                    ActionKeywords = [],
                    GlobalQueryEnabled = true
                },
                ["k"] = new PowerLauncher.Core.UserSettings.Plugin
                {
                    ID = "k",
                    Name = "WithKw",
                    Version = "1.0.0",
                    ActionKeywords = [],
                    GlobalQueryEnabled = false
                }
            }
        };

        settings.UpdatePluginSettings([globalOnly, withDefaultKw, nonQuery]);

        // Global-only with empty ActionKeywords is valid and preserved
        Assert.True(globalOnly.GlobalQueryEnabled);
        Assert.Empty(globalOnly.ActionKeywords);
        Assert.True(settings.GetPluginSettings("g")!.DefaultGlobalQueryEnabled);

        // Both empty and global disabled falls back to defaults
        Assert.False(withDefaultKw.GlobalQueryEnabled);
        Assert.Equal(["kw"], withDefaultKw.ActionKeywords);
        Assert.Equal(["kw"], settings.GetPluginSettings("k")!.ActionKeywords);

        // New plugin without settings gets defaults from metadata (default false, priority 0)
        Assert.False(nonQuery.GlobalQueryEnabled);
        Assert.Empty(nonQuery.ActionKeywords);
        Assert.False(settings.GetPluginSettings("n")!.GlobalQueryEnabled);
        Assert.Equal(0, nonQuery.Priority);
        Assert.Equal(0, settings.GetPluginSettings("n")!.Priority);
    }

    [Fact]
    public async Task GetContextMenusForPluginAsync_ReturnsItemsAndHandlesErrors()
    {
        TestPlugin goodPlugin = new()
        {
            ContextMenuItems = [new ContextMenuItem { Header = "Menu 1" }, new ContextMenuItem { Header = "Menu 2" }]
        };
        TestPlugin throwingPlugin = new() { ThrowOnContextMenu = true };
        MinimalPlugin noMenuPlugin = new();

        PluginMetadata goodMeta = CreateMetadata("good", "Good", goodPlugin);
        PluginMetadata badMeta = CreateMetadata("bad", "Bad", throwingPlugin);
        PluginMetadata noMenuMeta = CreateMetadata("nomenu", "NoMenu", noMenuPlugin);

        await using PluginManager manager = new(NullLoggerFactory.Instance, [goodMeta, badMeta, noMenuMeta]);
        await manager.InitializePluginsAsync();

        Result dummyResult = new() { Title = "Item" };
        ActionContext dummyContext = new()
        {
            ResultPosition = new Point(0, 0)
        };

        using ContextMenuSession goodMenus = await manager.GetContextMenusForPluginAsync("good", dummyResult, dummyContext, TestContext.Current.CancellationToken);
        Assert.Equal(["Menu 1", "Menu 2"], goodMenus.Items.Select(r => r.Header));

        using ContextMenuSession badMenus = await manager.GetContextMenusForPluginAsync("bad", dummyResult, dummyContext, TestContext.Current.CancellationToken);
        Assert.Empty(badMenus.Items);

        using ContextMenuSession noMenus = await manager.GetContextMenusForPluginAsync("nomenu", dummyResult, dummyContext, TestContext.Current.CancellationToken);
        Assert.Empty(noMenus.Items);

        // IsExtendedOnly items are filtered out unless ShowExtendedContextMenu is true
        TestPlugin extendedPlugin = new()
        {
            ContextMenuItems =
            [
                new ContextMenuItem { Header = "Normal" },
                new ContextMenuItem { Header = "Extended", IsExtendedOnly = true }
            ]
        };
        PluginMetadata extendedMeta = CreateMetadata("extended", "Extended", extendedPlugin);
        await using PluginManager extendedManager = new(NullLoggerFactory.Instance, [extendedMeta]);
        await extendedManager.InitializePluginsAsync();

        using ContextMenuSession normalSession = await extendedManager.GetContextMenusForPluginAsync(
            "extended", dummyResult, new ActionContext { ResultPosition = default, ShowExtendedContextMenu = false }, TestContext.Current.CancellationToken);
        Assert.Equal(["Normal"], normalSession.Items.Select(i => i.Header));

        using ContextMenuSession extendedSession = await extendedManager.GetContextMenusForPluginAsync(
            "extended", dummyResult, new ActionContext { ResultPosition = default, ShowExtendedContextMenu = true }, TestContext.Current.CancellationToken);
        Assert.Equal(["Normal", "Extended"], extendedSession.Items.Select(i => i.Header));
    }

    [Fact]
    public async Task GenerateMagicQuery_RespectsPluginPriorityAndSkipsDisabledOrThrowingPlugins()
    {
        MagicPlugin highNull = new() { MagicResult = null };
        MagicPlugin throwingHigher = new() { ThrowOnMagic = true };
        MagicPlugin disabledHighest = new() { MagicResult = "disabled-query" };
        MagicPlugin lowWinner = new() { MagicResult = "winner-query" };

        PluginMetadata m1 = CreateMetadata("1", "HighNull", highNull, []);
        PluginMetadata m2 = CreateMetadata("2", "Throwing", throwingHigher, []);
        PluginMetadata m3 = CreateMetadata("3", "Disabled", disabledHighest, [], disabled: true);
        PluginMetadata m4 = CreateMetadata("4", "LowWinner", lowWinner, []);

        PluginsSettings settings = new()
        {
            Plugins =
            {
                ["3"] = new PowerLauncher.Core.UserSettings.Plugin { ID = "3", Name = "Disabled", Version = "1.0.0", ActionKeywords = [], Priority = 10, Disabled = true },
                ["1"] = new PowerLauncher.Core.UserSettings.Plugin { ID = "1", Name = "HighNull", Version = "1.0.0", ActionKeywords = [], Priority = 5 },
                ["2"] = new PowerLauncher.Core.UserSettings.Plugin { ID = "2", Name = "Throwing", Version = "1.0.0", ActionKeywords = [], Priority = 1 },
                ["4"] = new PowerLauncher.Core.UserSettings.Plugin { ID = "4", Name = "LowWinner", Version = "1.0.0", ActionKeywords = [], Priority = -5 },
            }
        };
        await using PluginManager manager = new(NullLoggerFactory.Instance, [m4, m1, m3, m2]);
        manager.LoadPlugins(settings);
        await manager.InitializePluginsAsync();

        Assert.Equal(10, m3.Priority);
        Assert.Equal(5, m1.Priority);
        Assert.Equal(1, m2.Priority);
        Assert.Equal(-5, m4.Priority);
        Assert.Equal("winner-query", manager.GenerateMagicQuery());

        // Updating priority updates magic query precedence, dense ranks, and persisted settings immediately
        MagicPlugin otherWinner = new() { MagicResult = "new-winner" };
        PluginMetadata m4Default = CreateMetadata("4", "LowWinner", lowWinner, []);
        PluginMetadata m5 = CreateMetadata("5", "NewWinner", otherWinner, []);
        await using PluginManager manager2 = new(NullLoggerFactory.Instance, [m4Default, m5]);
        PluginsSettings settings2 = new();
        manager2.LoadPlugins(settings2);
        await manager2.InitializePluginsAsync();

        // Both default to 0, so equal rank and registration order (m4 before m5)
        Assert.Equal(0, manager2.GetPluginRanks()["4"]);
        Assert.Equal(0, manager2.GetPluginRanks()["5"]);
        Assert.Equal("winner-query", manager2.GenerateMagicQuery());

        manager2.SetPluginPriority("5", 1);
        Assert.Equal(1, m5.Priority);
        Assert.Equal(1, settings2.GetPluginSettings("5")!.Priority);
        Assert.True(manager2.GetPluginRanks()["5"] < manager2.GetPluginRanks()["4"]);
        Assert.Equal("new-winner", manager2.GenerateMagicQuery());

        manager2.SetPluginPriority("5", -1);
        Assert.True(manager2.GetPluginRanks()["4"] < manager2.GetPluginRanks()["5"]);
        Assert.Equal("winner-query", manager2.GenerateMagicQuery());
    }

    [Fact]
    public async Task DisposeAsync_DisposesInitializedAndFailedPluginsOnly()
    {
        TestPlugin goodPlugin = new();
        TestPlugin failedPlugin = new() { ThrowOnInit = true };
        TestPlugin uninitializedPlugin = new();

        PluginMetadata goodMeta = CreateMetadata("good", "Good", goodPlugin);
        PluginMetadata failedMeta = CreateMetadata("failed", "Failed", failedPlugin);

        PluginManager manager = new(NullLoggerFactory.Instance, [goodMeta, failedMeta]);
        await manager.InitializePluginsAsync();
        await manager.DisposeAsync();

        Assert.True(goodPlugin.Disposed);
        Assert.True(failedPlugin.Disposed);

        PluginMetadata uninitMeta = CreateMetadata("uninit", "Uninit", uninitializedPlugin);
        PluginManager uninitManager = new(NullLoggerFactory.Instance, [uninitMeta]);
        await uninitManager.DisposeAsync();

        Assert.False(uninitializedPlugin.Disposed);
    }

    [Fact]
    public async Task SetPluginDisabledAsync_SkipsDisabledOnStartup_AndCallsDisposeAndInitOnToggle()
    {
        LifecycleTrackingPlugin disabledAtStart = new();
        LifecycleTrackingPlugin enabledAtStart = new();
        LifecycleTrackingPlugin failingOnEnable = new() { ThrowOnInit = true };

        PluginMetadata mDisabled = CreateMetadata("p-dis", "Disabled Plugin", disabledAtStart, disabled: true);
        PluginMetadata mEnabled = CreateMetadata("p-en", "Enabled Plugin", enabledAtStart, disabled: false);
        PluginMetadata mFailing = CreateMetadata("p-fail", "Failing Plugin", failingOnEnable, disabled: true);

        PluginsSettings settings = new()
        {
            Plugins =
            {
                ["p-dis"] = new PowerLauncher.Core.UserSettings.Plugin { ID = "p-dis", Name = "Disabled Plugin", Version = "1.0.0", ActionKeywords = [], Disabled = true },
                ["p-en"] = new PowerLauncher.Core.UserSettings.Plugin { ID = "p-en", Name = "Enabled Plugin", Version = "1.0.0", ActionKeywords = [], Disabled = false },
                ["p-fail"] = new PowerLauncher.Core.UserSettings.Plugin { ID = "p-fail", Name = "Failing Plugin", Version = "1.0.0", ActionKeywords = [], Disabled = true },
            }
        };

        FakeNotificationAPI notifications = new();
        PluginContextServices services = TestFactory.CreateContextServices(notifications: notifications);

        await using PluginManager manager = new(NullLoggerFactory.Instance, [mDisabled, mEnabled, mFailing]);
        manager.LoadPlugins(settings);
        await manager.InitializePluginsAsync(services);

        // Disabled plugins are NOT initialized on startup
        Assert.Equal(0, disabledAtStart.InitCount);
        Assert.Equal(1, enabledAtStart.InitCount);
        Assert.Equal(0, failingOnEnable.InitCount);
        Assert.Single(manager.GetAllInitializedPlugins());

        // Disabling an enabled plugin calls DisposeAsync and removes it from initialized plugins
        Assert.True(await manager.SetPluginDisabledAsync("p-en", disabled: true));
        Assert.True(mEnabled.Disabled);
        Assert.True(settings.GetPluginSettings("p-en")!.Disabled);
        Assert.Equal(1, enabledAtStart.DisposeCount);
        Assert.Empty(manager.GetAllInitializedPlugins());

        // Enabling a disabled plugin calls InitAsync
        Assert.True(await manager.SetPluginDisabledAsync("p-dis", disabled: false));
        Assert.False(mDisabled.Disabled);
        Assert.False(settings.GetPluginSettings("p-dis")!.Disabled);
        Assert.Equal(1, disabledAtStart.InitCount);
        Assert.Single(manager.GetAllInitializedPlugins());

        // Re-enabling previously disposed plugin calls InitAsync again
        Assert.True(await manager.SetPluginDisabledAsync("p-en", disabled: false));
        Assert.Equal(2, enabledAtStart.InitCount);
        Assert.Equal(2, manager.GetAllInitializedPlugins().Count);

        // Enabling a plugin that throws on InitAsync reverts to disabled and notifies
        Assert.False(await manager.SetPluginDisabledAsync("p-fail", disabled: false));
        Assert.True(mFailing.Disabled);
        Assert.True(settings.GetPluginSettings("p-fail")!.Disabled);
        Assert.Single(notifications.Messages);
    }

    private sealed class LifecycleTrackingPlugin : IPlugin
    {
        public bool ThrowOnInit { get; init; }
        public int InitCount { get; private set; }
        public int DisposeCount { get; private set; }

        public ValueTask InitAsync(PluginInitContext context)
        {
            InitCount++;
            if (ThrowOnInit)
                throw new InvalidOperationException("Init boom");
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return ValueTask.CompletedTask;
        }
    }

    private static async Task<List<Result>> CollectAsync(IAsyncEnumerable<Result> source, CancellationToken token)
    {
        List<Result> results = [];
        await foreach (Result item in source.WithCancellation(token))
            results.Add(item);
        return results;
    }

    private sealed class MinimalPlugin : IPlugin
    {
        public ValueTask InitAsync(PluginInitContext context) => ValueTask.CompletedTask;
    }

    private sealed class TestPlugin : IPlugin, IContextMenu
    {
        public bool ThrowOnInit { get; init; }
        public bool ThrowOnContextMenu { get; init; }
        public List<ContextMenuItem> ContextMenuItems { get; init; } = [];
        public bool Disposed { get; private set; }

        public ValueTask InitAsync(PluginInitContext context)
        {
            if (ThrowOnInit)
                throw new InvalidOperationException("Init failed");

            return ValueTask.CompletedTask;
        }

        public async IAsyncEnumerable<Result> QueryAsync(
            Query query,
            [EnumeratorCancellation] CancellationToken token)
        {
            yield break;
        }

        public IEnumerable<ContextMenuItem> LoadContextMenus(Result selectedResult, ActionContext context)
        {
            if (ThrowOnContextMenu)
                throw new InvalidOperationException("Context menu failed");

            return ContextMenuItems;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StreamingTestPlugin(Func<Query, CancellationToken, IAsyncEnumerable<Result>> queryHandler)
        : IPlugin
    {
        public ValueTask InitAsync(PluginInitContext context) => ValueTask.CompletedTask;

        public IAsyncEnumerable<Result> QueryAsync(Query query, CancellationToken token)
            => queryHandler(query, token);
    }

    private sealed class MagicPlugin : IPlugin, IMagicQueryProvider
    {
        public string? MagicResult { get; init; }
        public bool ThrowOnMagic { get; init; }

        public ValueTask InitAsync(PluginInitContext context) => ValueTask.CompletedTask;

        public string? GenerateMagicQuery()
        {
            if (ThrowOnMagic)
                throw new InvalidOperationException("Magic query failed");

            return MagicResult;
        }
    }
}

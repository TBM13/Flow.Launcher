using Flow.Launcher.Plugin.ProcessKiller;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.Tests.TestUtilities;
using ProcessKillerSettings = Flow.Launcher.Plugin.ProcessKiller.Settings.Settings;

namespace Flow.Launcher.Tests.Plugins.ProcessKiller;

public class ProcessKillerTests
{
    private static async Task<Main> CreatePluginAsync(ProcessKillerSettings? settings = null)
    {
        FakeStorageAPI storage = new FakeStorageAPI().WithSettings(settings ?? new ProcessKillerSettings());

        Main plugin = new();
        await plugin.InitAsync(TestFactory.CreateInitContext(storage: storage));
        return plugin;
    }

    [Fact]
    public async Task ExecuteQuery_VisibleWindowBoost_WindowTitleSetting_AndKillAllInstances()
    {
        Main plugin = await CreatePluginAsync(new ProcessKillerSettings
        {
            ShowWindowTitle = true,
            PutVisibleWindowProcessesTop = true
        });

        List<ProcessInfo> processes =
        [
            new(101, "chrome", @"C:\Program Files\Chrome\chrome.exe", "GitHub - Chrome", AnyWindowVisible: true),
            new(102, "chrome", @"C:\Program Files\Chrome\chrome.exe", null, AnyWindowVisible: false),
            new(201, "notepad", @"C:\Windows\notepad.exe", "notes.txt - Notepad", AnyWindowVisible: true)
        ];

        CancellationToken ct = TestContext.Current.CancellationToken;

        // Home query returns empty
        Assert.Empty(plugin.ExecuteQuery(TestFactory.CreateHomeQuery(), processes, ct));

        // Searching "chrome" matches both chrome instances + synthetic "Kill all instances" (score 2000)
        List<Result> chromeResults = [.. plugin.ExecuteQuery(TestFactory.CreateQuery("chrome", "kill"), processes, ct)];
        Assert.Equal(3, chromeResults.Count);

        Result visibleChrome = Assert.Single(chromeResults, r => r.Title == "GitHub - Chrome");
        Result hiddenChrome = Assert.Single(chromeResults, r => r.Title == "chrome - 102");
        Result killAll = Assert.Single(chromeResults, r => r.Title == "Kill all instances of \"chrome\"");

        Assert.True(visibleChrome.Score > hiddenChrome.Score);
        Assert.True(visibleChrome.AddSelectedCount);
        Assert.Equal(2000, killAll.Score);
        Assert.Equal("Kill 2 processes", killAll.SubTitle);

        // Empty keyword browse should not apply AddSelectedCount
        List<Result> browseResults = [.. plugin.ExecuteQuery(TestFactory.CreateQuery("", "kill"), processes, ct)];
        Assert.All(browseResults, r => Assert.False(r.AddSelectedCount));
    }

    [Fact]
    public async Task ExecuteQuery_DoesNotAddKillAllWhenOnlySubsetOfInstancesMatched()
    {
        Main plugin = await CreatePluginAsync();

        List<ProcessInfo> processes =
        [
            new(101, "chrome", @"C:\Program Files\Chrome\chrome.exe", "UniqueTabTitle", AnyWindowVisible: true),
            new(102, "chrome", @"C:\Program Files\Chrome\chrome.exe", "OtherTab", AnyWindowVisible: false)
        ];

        List<Result> results = [.. plugin.ExecuteQuery(TestFactory.CreateQuery("UniqueTabTitle", "kill"), processes, TestContext.Current.CancellationToken)];
        Assert.Single(results);
        Assert.DoesNotContain(results, r => r.Title.StartsWith("Kill all", StringComparison.Ordinal));
    }
}

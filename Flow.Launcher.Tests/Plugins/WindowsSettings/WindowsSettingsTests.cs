using Flow.Launcher.Plugin.WindowsSettings;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Plugins.WindowsSettings;

public class WindowsSettingsTests
{
    private static async Task<Main> CreateInitializedPluginAsync()
    {
        Main plugin = new();
        await plugin.InitAsync(TestFactory.CreateInitContext());
        return plugin;
    }

    [Fact]
    public async Task QueryAsync_HomeAndEmptyKeyword_ReturnRootSettingPages()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Main plugin = await CreateInitializedPluginAsync();

        List<Result> homeResults = await plugin.QueryAsync(TestFactory.CreateHomeQuery(), ct).ToListAsync(ct);
        List<Result> emptyCfgResults = await plugin.QueryAsync(TestFactory.CreateQuery("", actionKeyword: "cfg"), ct).ToListAsync(ct);

        Assert.NotEmpty(homeResults);
        Assert.Equal(homeResults.Count, emptyCfgResults.Count);
        Assert.Contains(homeResults, r => r.Title == "System");
    }

    [Fact]
    public async Task QueryAsync_PathNavigation_SupportsForwardAndBackSlashes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Main plugin = await CreateInitializedPluginAsync();

        List<Result> forwardSlash = await plugin.QueryAsync(
            TestFactory.CreateQuery("Settings/System/", actionKeyword: "cfg"), ct).ToListAsync(ct);
        List<Result> backSlash = await plugin.QueryAsync(
            TestFactory.CreateQuery(@"Settings\System\", actionKeyword: "cfg"), ct).ToListAsync(ct);

        Assert.NotEmpty(forwardSlash);
        Assert.Equal(forwardSlash.Count, backSlash.Count);
        Assert.Contains(forwardSlash, r => r.Title == "Display");

        // Scoped fuzzy search inside Settings/System/
        List<Result> scoped = await plugin.QueryAsync(
            TestFactory.CreateQuery("Settings/System/Display", actionKeyword: "cfg"), ct).ToListAsync(ct);
        Assert.Contains(scoped, r => r.Title == "Display" && r.Score > 0 && r.AddSelectedCount);
    }

    [Fact]
    public async Task QueryAsync_GlobalFlatSearch_FindsNestedSettings()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Main plugin = await CreateInitializedPluginAsync();

        List<Result> results = await plugin.QueryAsync(
            TestFactory.CreateQuery("Windows Update"), ct).ToListAsync(ct);

        Assert.Contains(results, r => r.Title.Contains("Windows Update", StringComparison.OrdinalIgnoreCase));
    }
}

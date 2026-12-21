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

    [Fact]
    public async Task QueryAsync_ScopedSearchAndRecursiveSearch_BehaveConsistently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Main plugin = await CreateInitializedPluginAsync();

        // Non-recursive scoped search only checks the current page (System)
        List<Result> nonRecursive = await plugin.QueryAsync(
            TestFactory.CreateQuery("Settings/System/Brightness", actionKeyword: "cfg"), ct).ToListAsync(ct);
        Assert.DoesNotContain(nonRecursive, r => r.Title == "Brightness");

        // Recursive scoped search checks current page + subpages (supports forward and backslashes)
        List<Result> recursiveForward = await plugin.QueryAsync(
            TestFactory.CreateQuery("Settings/System/>Brightness", actionKeyword: "cfg"), ct).ToListAsync(ct);
        Assert.Contains(recursiveForward, r => r.Title == "Brightness" && r.Score > 0 && r.AddSelectedCount);

        List<Result> recursiveBackslash = await plugin.QueryAsync(
            TestFactory.CreateQuery(@"Settings\System\>Brightness", actionKeyword: "cfg"), ct).ToListAsync(ct);
        Assert.Equal(recursiveForward.Count, recursiveBackslash.Count);

        // Deeply nested setting inside Settings/System/Display/Color profile/
        List<Result> deepRecursive = await plugin.QueryAsync(
            TestFactory.CreateQuery("Settings/System/>Display Color Calibration", actionKeyword: "cfg"), ct).ToListAsync(ct);
        Assert.Contains(deepRecursive, r => r.Title == "Display Color Calibration");

        // Recursive search also includes direct children on the current page
        List<Result> currentPageMatch = await plugin.QueryAsync(
            TestFactory.CreateQuery("Settings/System/>Display", actionKeyword: "cfg"), ct).ToListAsync(ct);
        Assert.Contains(currentPageMatch, r => r.Title == "Display");

        // Does not leak outside the scoped page
        List<Result> scopedOut = await plugin.QueryAsync(
            TestFactory.CreateQuery("Settings/System/>Windows Update", actionKeyword: "cfg"), ct).ToListAsync(ct);
        Assert.DoesNotContain(scopedOut, r => r.Title == "Windows Update");

        // Unscoped '>' prefix searches all settings
        List<Result> rootRecursive = await plugin.QueryAsync(
            TestFactory.CreateQuery(">Brightness", actionKeyword: "cfg"), ct).ToListAsync(ct);
        Assert.Contains(rootRecursive, r => r.Title == "Brightness" && r.Score > 0 && r.AddSelectedCount);

        // Bare '>' returns empty (both scoped and unscoped)
        Assert.Empty(await plugin.QueryAsync(TestFactory.CreateQuery("Settings/System/>", actionKeyword: "cfg"), ct).ToListAsync(ct));
        Assert.Empty(await plugin.QueryAsync(TestFactory.CreateQuery("Settings/System/>   ", actionKeyword: "cfg"), ct).ToListAsync(ct));
        Assert.Empty(await plugin.QueryAsync(TestFactory.CreateQuery(">", actionKeyword: "cfg"), ct).ToListAsync(ct));
        Assert.Empty(await plugin.QueryAsync(TestFactory.CreateQuery(">   ", actionKeyword: "cfg"), ct).ToListAsync(ct));

        // Leading space before '>' is still recognized as recursive
        List<Result> spacedRecursive = await plugin.QueryAsync(
            TestFactory.CreateQuery("Settings/System/ >Brightness", actionKeyword: "cfg"), ct).ToListAsync(ct);
        Assert.Contains(spacedRecursive, r => r.Title == "Brightness");

        // Invalid explicit path returns empty instead of falling back to flat search
        Assert.Empty(await plugin.QueryAsync(TestFactory.CreateQuery("Settings/DoesNotExist/Brightness", actionKeyword: "cfg"), ct).ToListAsync(ct));
        Assert.Empty(await plugin.QueryAsync(TestFactory.CreateQuery("DoesNotExist/Display", actionKeyword: "cfg"), ct).ToListAsync(ct));
    }
}

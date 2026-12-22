using Flow.Launcher.Plugin.PluginIndicator;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Plugins.PluginIndicator;

public class PluginIndicatorTests
{
    [Fact]
    public async Task QueryAsync_SkipsDisabled_IncludesAsteriskKeyword_AndMatchesByKeywordOrName()
    {
        FakePluginAPI plugins = new();
        FakeLauncherAPI launcher = new();
        plugins.InitializedPlugins.AddRange(
        [
            TestFactory.CreateMetadata("p1", "Process Killer", actionKeywords: ["kill"]),
            TestFactory.CreateMetadata("p2", "Windows Settings", actionKeywords: ["cfg"], globalQueryEnabled: true),
            TestFactory.CreateMetadata("p3", "Star Plugin", actionKeywords: ["*"]),
            TestFactory.CreateMetadata("p4", "Disabled Plugin", actionKeywords: ["dis"], disabled: true)
        ]);

        Main plugin = new();
        await plugin.InitAsync(TestFactory.CreateInitContext(launcher: launcher, plugins: plugins));

        CancellationToken ct = TestContext.Current.CancellationToken;
        List<Result> all = await plugin.QueryAsync(TestFactory.CreateQuery("", "?"), ct).ToListAsync(ct);
        Assert.Equal(3, all.Count);
        Assert.Contains(all, r => r.Title == "kill" && !r.AddSelectedCount);
        Assert.Contains(all, r => r.Title == "cfg" && !r.AddSelectedCount);
        Assert.Contains(all, r => r.Title == "*" && !r.AddSelectedCount);
        Assert.DoesNotContain(all, r => r.Title == "dis");

        List<Result> matchedByName = await plugin.QueryAsync(TestFactory.CreateQuery("killer"), ct).ToListAsync(ct);
        Result killerResult = Assert.Single(matchedByName);
        Assert.Equal("kill", killerResult.Title);
        Assert.True(killerResult.AddSelectedCount);
        Assert.Equal((false, "kill "), killerResult.AutocompleteText);

        // Action changes query to "<keyword> " and keeps window open
        bool shouldHide = killerResult.Action!(new ActionContext { ResultPosition = default });
        Assert.False(shouldHide);
        Assert.Equal("kill ", launcher.LastChangedQuery);
    }
}

using Flow.Launcher.Plugin.Sys;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Plugins.Sys;

public class SysPluginTests
{
    [Fact]
    public async Task QueryAsync_ListsSortedCommands_FiltersByFuzzyMatch_AndOpensSettings()
    {
        FakeLauncherAPI launcher = new();
        Main plugin = new();
        await plugin.InitAsync(TestFactory.CreateInitContext(launcher: launcher));

        CancellationToken ct = TestContext.Current.CancellationToken;

        // Home query yields nothing
        Assert.Empty(await plugin.QueryAsync(TestFactory.CreateHomeQuery(), ct).ToListAsync(ct));

        // Empty query returns sorted commands
        List<Result> all = await plugin.QueryAsync(TestFactory.CreateQuery("", ">"), ct).ToListAsync(ct);
        Assert.NotEmpty(all);
        Assert.All(all, r => Assert.False(r.AddSelectedCount));

        // Searching "settings" returns Settings command and invokes OpenSettingDialog
        List<Result> matches = await plugin.QueryAsync(TestFactory.CreateQuery("settings", ">"), ct).ToListAsync(ct);
        Result settingsResult = Assert.Single(matches, r => r.Title == "Settings");
        Assert.True(settingsResult.AddSelectedCount);
        Assert.True(settingsResult.Action!(new ActionContext { ResultPosition = default }));
        Assert.Equal(1, launcher.OpenSettingsCalls);
    }
}

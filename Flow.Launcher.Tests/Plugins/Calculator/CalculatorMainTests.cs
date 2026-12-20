using Flow.Launcher.Plugin.Calculator;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Plugins.Calculator;

public class CalculatorMainTests
{
    [Fact]
    public async Task QueryAsync_EvaluatesExpressions_SkipsShortInput_AndSurfacesMathErrors()
    {
        FakePublicAPI api = new();
        Main plugin = new();
        await plugin.InitAsync(TestFactory.CreateInitContext(api));

        CancellationToken ct = TestContext.Current.CancellationToken;

        // Home query and 1-char queries are skipped
        Assert.Empty(await plugin.QueryAsync(TestFactory.CreateHomeQuery(), ct).ToListAsync(ct));
        Assert.Empty(await plugin.QueryAsync(TestFactory.CreateQuery("5"), ct).ToListAsync(ct));

        // Integer result shows hex in subtitle
        List<Result> intResults = await plugin.QueryAsync(TestFactory.CreateQuery("10 + 6"), ct).ToListAsync(ct);
        Result intResult = Assert.Single(intResults);
        Assert.Equal("16", intResult.Title);
        Assert.Equal("0x10", intResult.SubTitle);
        Assert.Equal("16", intResult.CopyText);

        // Decimal result has empty subtitle
        List<Result> decResults = await plugin.QueryAsync(TestFactory.CreateQuery("10 / 4"), ct).ToListAsync(ct);
        Result decResult = Assert.Single(decResults);
        Assert.Equal("2.5", decResult.Title);
        Assert.Equal(string.Empty, decResult.SubTitle);

        // Divide by zero returns an Error result instead of throwing
        List<Result> errResults = await plugin.QueryAsync(TestFactory.CreateQuery("1 / 0"), ct).ToListAsync(ct);
        Result errResult = Assert.Single(errResults);
        Assert.Equal("Error", errResult.Title);
        Assert.Equal(300, errResult.Score);
    }
}

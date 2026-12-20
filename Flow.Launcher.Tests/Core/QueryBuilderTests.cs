using System.Collections.Frozen;
using Flow.Launcher.Core;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Core;

public class QueryBuilderTests
{
    private static FrozenDictionary<string, PluginMetadata> CreateNonGlobalMap(params (string Keyword, bool Disabled)[] items)
    {
        Dictionary<string, PluginMetadata> map = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (keyword, disabled) in items)
        {
            map[keyword] = TestFactory.CreateMetadata(
                id: $"plugin-{keyword}",
                name: $"Plugin {keyword}",
                actionKeywords: [keyword],
                disabled: disabled);
        }

        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \t  ")]
    public void Build_EmptyOrWhitespace_ReturnsHomeQuery(string raw)
    {
        Query q = QueryBuilder.Build(raw, isRequery: true, CreateNonGlobalMap(("kill", false)));

        Assert.True(q.IsHomeQuery);
        Assert.True(q.IsReQuery);
        Assert.Equal(string.Empty, q.OriginalQuery);
        Assert.Equal(string.Empty, q.ActionKeyword);
        Assert.Equal(string.Empty, q.Search);
    }

    [Fact]
    public void Build_MatchingActionKeyword_ExtractsKeywordAndTrimmedSearch()
    {
        var map = CreateNonGlobalMap(("kill", false), ("svc", false));

        Query withSearch = QueryBuilder.Build("  kill   chrome tabs  ", isRequery: false, map);
        Assert.False(withSearch.IsHomeQuery);
        Assert.Equal("kill", withSearch.ActionKeyword);
        Assert.Equal("chrome tabs", withSearch.Search);
        Assert.Equal("  kill   chrome tabs  ", withSearch.OriginalQuery);

        Query keywordOnly = QueryBuilder.Build("svc", isRequery: false, map);
        Assert.Equal("svc", keywordOnly.ActionKeyword);
        Assert.Equal(string.Empty, keywordOnly.Search);
    }

    [Fact]
    public void Build_SingleCharSymbolKeyword_SplitsWithoutSpace()
    {
        var map = CreateNonGlobalMap((">", false), ("a", false));

        Query symbolWithSearch = QueryBuilder.Build(">shutdown", isRequery: false, map);
        Assert.Equal(">", symbolWithSearch.ActionKeyword);
        Assert.Equal("shutdown", symbolWithSearch.Search);

        Query symbolWithSpace = QueryBuilder.Build(">   restart", isRequery: false, map);
        Assert.Equal(">", symbolWithSpace.ActionKeyword);
        Assert.Equal("restart", symbolWithSpace.Search);

        // Single alphanumeric keyword must NOT split words starting with it
        Query wordStartingWithA = QueryBuilder.Build("apple", isRequery: false, map);
        Assert.Equal(string.Empty, wordStartingWithA.ActionKeyword);
        Assert.Equal("apple", wordStartingWithA.Search);
    }

    [Fact]
    public void Build_DisabledPluginKeyword_FallsBackToGlobalQuery()
    {
        var map = CreateNonGlobalMap(("kill", true), (">", true));

        Query q1 = QueryBuilder.Build("kill chrome", isRequery: false, map);
        Assert.Equal(string.Empty, q1.ActionKeyword);
        Assert.Equal("kill chrome", q1.Search);

        Query q2 = QueryBuilder.Build(">shutdown", isRequery: false, map);
        Assert.Equal(string.Empty, q2.ActionKeyword);
        Assert.Equal(">shutdown", q2.Search);
    }

    [Fact]
    public void Build_GlobalQuery_ReusesOriginalStringWhenAlreadyTrimmed()
    {
        string raw = "notepad";
        Query q = QueryBuilder.Build(raw, isRequery: false, CreateNonGlobalMap());

        Assert.Equal(string.Empty, q.ActionKeyword);
        Assert.Same(raw, q.Search);
    }
}

using Flow.Launcher.Core.Text;

namespace Flow.Launcher.Tests.Core.Text;

public class StringMatcherTests
{
    private const int ScoreThreshold = 50;

    private readonly StringMatcher _matcher = new();

    [Theory]
    [InlineData("conectividad", "Servicio de administración de conectividad móvil")]
    [InlineData("conectividad móvil", "Servicio de administración de conectividad móvil")]
    [InlineData("conectividad movil", "Servicio de administración de conectividad móvil")]
    [InlineData("administracion", "Servicio de administración de conectividad móvil")]
    [InlineData("administración", "Servicio de administración de conectividad móvil")]
    [InlineData("móvil", "Servicio de administración de conectividad móvil")]
    [InlineData("movil", "Servicio de administración de conectividad móvil")]
    [InlineData("mcmsvc", "mcmsvc")]
    [InlineData("Store", "Microsoft Store")]
    [InlineData("store", "Microsoft Store")]
    [InlineData("Microsoft", "Microsoft Store")]
    [InlineData("Microsoft Store", "Microsoft Store")]
    [InlineData("ms", "Microsoft Store")]
    [InlineData("ms store", "Microsoft Store")]
    public void FuzzySearch_ReportedScenarios_Match(string query, string candidate)
    {
        int score = _matcher.FuzzySearch(query, candidate);

        Assert.True(score >= ScoreThreshold);
    }

    [Theory]
    [InlineData("red", "Servicio de administración de red")]
    [InlineData("service", "Windows Search Device Service")]
    [InlineData("Store", "System Tools Or Registry Editor - Store")]
    public void FuzzySearch_GreedySubsequenceTrap_StillFindsWholeWordLater(string query, string candidate)
    {
        int score = _matcher.FuzzySearch(query, candidate);

        Assert.True(score >= ScoreThreshold);
    }

    [Fact]
    public void FuzzySearch_StoreRankingOrder_IsMonotonic()
    {
        string[] ordered =
        [
            "Store",
            "Store App",
            "Storefront",
            "Microsoft Store",
            "AppStore",
            "Restore"
        ];

        int[] scores = ordered.Select(c =>
        {
            int score = _matcher.FuzzySearch("Store", c);
            Assert.True(score > 0, $"Expected '{c}' to match 'Store'");
            return score;
        }).ToArray();

        for (int i = 0; i < scores.Length - 1; i++)
        {
            Assert.True(
                scores[i] > scores[i + 1],
                $"Expected '{ordered[i]}' ({scores[i]}) > '{ordered[i + 1]}' ({scores[i + 1]})");
        }
    }

    [Fact]
    public void FuzzySearch_WordPositionAndAcronymRanking_AreCorrect()
    {
        int worldFirst = _matcher.FuzzySearch("world", "world hello");
        int worldSecond = _matcher.FuzzySearch("world", "hello world");
        Assert.True(worldFirst > 0 && worldSecond > 0);
        Assert.True(worldFirst > worldSecond);

        int exactVsc = _matcher.FuzzySearch("vsc", "VSC");
        int prefixVscode = _matcher.FuzzySearch("vsc", "vscode");
        Assert.True(exactVsc > 0 && prefixVscode > 0);
        Assert.True(exactVsc > prefixVscode);

        int inOrderService = _matcher.FuzzySearch("servicio conectividad", "Servicio de administración de conectividad móvil");
        int outOfOrderService = _matcher.FuzzySearch("conectividad servicio", "Servicio de administración de conectividad móvil");
        Assert.True(inOrderService > 0 && outOfOrderService > 0);
        Assert.True(inOrderService > outOfOrderService);

        int inOrderStore = _matcher.FuzzySearch("microsoft store", "Microsoft Store");
        int outOfOrderStore = _matcher.FuzzySearch("store microsoft", "Microsoft Store");
        Assert.True(inOrderStore > 0 && outOfOrderStore > 0);
        Assert.True(inOrderStore > outOfOrderStore);
    }

    [Theory]
    [InlineData("vsc", "Visual Studio Code")]
    [InlineData("vs 2019", "Visual Studio 2019")]
    [InlineData("vs code", "Visual Studio Code")]
    [InlineData("wincalc", "Windows Calculator")]
    [InlineData("one note", "OneNote")]
    [InlineData("power toys", "PowerToys")]
    [InlineData("code", "VSCode")]
    [InlineData("ntpd", "Notepad")]
    [InlineData("chrm", "Chrome")]
    [InlineData("microsoft e", "Microsoft Edge")]
    public void FuzzySearch_AcronymCamelCaseSpacedAndAbbreviation_Match(string query, string candidate)
    {
        int score = _matcher.FuzzySearch(query, candidate);

        Assert.True(score >= ScoreThreshold);
    }

    [Theory]
    [InlineData("Store", "System Tools And Registry Viewer")]
    [InlineData("set", "Microsoft Edge Update")]
    [InlineData("s", "Microsoft")]
    [InlineData("store store", "Microsoft Store")]
    [InlineData("microsoft e", "Microsoft Store")]
    [InlineData("xyz", "Microsoft Store")]
    [InlineData("", "Microsoft Store")]
    [InlineData("Store", "")]
    [InlineData("   ", "Microsoft Store")]
    public void FuzzySearch_FalsePositivesAndEmpty_DoNotMatch(string query, string candidate)
    {
        int score = _matcher.FuzzySearch(query, candidate);

        Assert.Equal(0, score);
    }

    [Fact]
    public void FuzzySearch_SingleCharWordStartVsMidWord_BehavesCorrectly()
    {
        int wordStart = _matcher.FuzzySearch("s", "Microsoft Store");
        int midWord = _matcher.FuzzySearch("s", "Microsoft");

        Assert.True(wordStart > 0);
        Assert.Equal(0, midWord);
    }

    [Fact]
    public void FuzzySearchBest_Overloads_ReturnHighestScoringCandidate()
    {
        int best2 = _matcher.FuzzySearchBest("Store", "System Tools And Registry", "Microsoft Store");
        Assert.True(best2 > 0);
        Assert.Equal(_matcher.FuzzySearch("Store", "Microsoft Store"), best2);

        int best3 = _matcher.FuzzySearchBest("Store", "System Tools And Registry", "Restore", "Store App");
        Assert.True(best3 > 0);
        Assert.Equal(_matcher.FuzzySearch("Store", "Store App"), best3);

        int bestArr = _matcher.FuzzySearchBest("conectividad", ["", "   ", "mcmsvc", "Servicio de administración de conectividad móvil"]);
        Assert.True(bestArr > 0);
        Assert.Equal(_matcher.FuzzySearch("conectividad", "Servicio de administración de conectividad móvil"), bestArr);
    }

    [Fact]
    public void FuzzySearch_LongStringsAndManyTokens_DoNotThrowOrReject()
    {
        string longPrefix = string.Join(' ', Enumerable.Range(0, 120).Select(i => $"token{i}"));
        string longCandidate = $"{longPrefix} Conectividad Móvil";

        Assert.True(longCandidate.Length > 512);

        int score = _matcher.FuzzySearch("conectividad movil", longCandidate);
        Assert.True(score >= ScoreThreshold);
    }

    [Fact]
    public void FuzzySearch_ThreadQueryCache_StaysConsistentAcrossChangingAndLongQueries()
    {
        int first = _matcher.FuzzySearch("store", "Microsoft Store");
        int second = _matcher.FuzzySearch("store", "Store App");
        int third = _matcher.FuzzySearch("settings", "Display Settings");
        int fourth = _matcher.FuzzySearch("store", "Microsoft Store");

        Assert.True(first > 0);
        Assert.True(second > 0);
        Assert.True(third > 0);
        Assert.Equal(first, fourth);

        string longQuery = string.Join(' ', Enumerable.Range(0, 20).Select(i => $"word{i}"));
        Assert.True(longQuery.Length > 64);
        int longMatch = _matcher.FuzzySearch(longQuery, longQuery);
        Assert.Equal(165, longMatch);
    }

    [Fact]
    public void FuzzySearch_MultiTokenPass2Fallback_DoesNotOverlapClaimedSpan()
    {
        // "abc" only appears inside "xyzabc", while "xyzabc" is claimed in Pass 1 (longer token first).
        // "abc" must not reuse the already-claimed characters of "xyzabc".
        int score = _matcher.FuzzySearch("abc xyzabc", "xyzabc");
        Assert.Equal(0, score);
    }
}

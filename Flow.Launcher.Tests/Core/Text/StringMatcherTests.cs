using System.ComponentModel;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.Core.Text;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Tests.Core.Text;

public class StringMatcherTests
{
    private static StringMatcher CreateMatcher(SearchPrecision precision = SearchPrecision.Regular) =>
        new(new FakeSettingsAPI { QuerySearchPrecision = precision });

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
    public void FuzzySearch_ReportedScenarios_MatchAtRegularPrecision(string query, string candidate)
    {
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);
        MatchResult result = matcher.FuzzySearch(query, candidate);

        Assert.True(result.IsThresholdMet);
        Assert.True(result.Score >= (int)SearchPrecision.Regular);
    }

    [Theory]
    [InlineData("red", "Servicio de administración de red")]
    [InlineData("service", "Windows Search Device Service")]
    [InlineData("Store", "System Tools Or Registry Editor - Store")]
    public void FuzzySearch_GreedySubsequenceTrap_StillFindsWholeWordLater(string query, string candidate)
    {
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);
        MatchResult result = matcher.FuzzySearch(query, candidate);

        Assert.True(result.IsThresholdMet);
        Assert.True(result.Score >= (int)SearchPrecision.Regular);
    }

    [Fact]
    public void FuzzySearch_StoreRankingOrder_IsMonotonic()
    {
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);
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
            MatchResult r = matcher.FuzzySearch("Store", c);
            Assert.True(r.IsThresholdMet, $"Expected '{c}' to match 'Store'");
            return r.Score;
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
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);

        MatchResult worldFirst = matcher.FuzzySearch("world", "world hello");
        MatchResult worldSecond = matcher.FuzzySearch("world", "hello world");
        Assert.True(worldFirst.IsThresholdMet && worldSecond.IsThresholdMet);
        Assert.True(worldFirst.Score > worldSecond.Score);

        MatchResult exactVsc = matcher.FuzzySearch("vsc", "VSC");
        MatchResult prefixVscode = matcher.FuzzySearch("vsc", "vscode");
        Assert.True(exactVsc.IsThresholdMet && prefixVscode.IsThresholdMet);
        Assert.True(exactVsc.Score > prefixVscode.Score);

        MatchResult inOrderService = matcher.FuzzySearch("servicio conectividad", "Servicio de administración de conectividad móvil");
        MatchResult outOfOrderService = matcher.FuzzySearch("conectividad servicio", "Servicio de administración de conectividad móvil");
        Assert.True(inOrderService.IsThresholdMet && outOfOrderService.IsThresholdMet);
        Assert.True(inOrderService.Score > outOfOrderService.Score);

        MatchResult inOrderStore = matcher.FuzzySearch("microsoft store", "Microsoft Store");
        MatchResult outOfOrderStore = matcher.FuzzySearch("store microsoft", "Microsoft Store");
        Assert.True(inOrderStore.IsThresholdMet && outOfOrderStore.IsThresholdMet);
        Assert.True(inOrderStore.Score > outOfOrderStore.Score);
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
    public void FuzzySearch_AcronymCamelCaseSpacedAndAbbreviation_MatchAtRegular(string query, string candidate)
    {
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);
        MatchResult result = matcher.FuzzySearch(query, candidate);

        Assert.True(result.IsThresholdMet);
        Assert.True(result.Score >= (int)SearchPrecision.Regular);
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
    public void FuzzySearch_FalsePositivesAndEmpty_DoNotMatchAtRegular(string query, string candidate)
    {
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);
        MatchResult result = matcher.FuzzySearch(query, candidate);

        Assert.False(result.IsThresholdMet);
        Assert.Equal(0, result.Score);
    }

    [Fact]
    public void FuzzySearch_SingleCharWordStartVsMidWord_BehavesCorrectly()
    {
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);

        MatchResult wordStart = matcher.FuzzySearch("s", "Microsoft Store");
        MatchResult midWord = matcher.FuzzySearch("s", "Microsoft");

        Assert.True(wordStart.IsThresholdMet);
        Assert.False(midWord.IsThresholdMet);
    }

    [Fact]
    public void FuzzySearch_PrecisionNoneAndLow_RespectThresholdAndRejectNonMatches()
    {
        StringMatcher noneMatcher = CreateMatcher(SearchPrecision.None);
        StringMatcher lowMatcher = CreateMatcher(SearchPrecision.Low);

        // Unrelated strings must NEVER match even with SearchPrecision.None
        MatchResult unrelatedNone = noneMatcher.FuzzySearch("xyz", "Microsoft Store");
        Assert.False(unrelatedNone.IsThresholdMet);
        Assert.Equal(0, unrelatedNone.Score);

        MatchResult unrelatedLow = lowMatcher.FuzzySearch("xyz", "Microsoft Store");
        Assert.False(unrelatedLow.IsThresholdMet);
        Assert.Equal(0, unrelatedLow.Score);

        // Weak subsequence match passes Low and None, but not Regular
        MatchResult weakLow = lowMatcher.FuzzySearch("Store", "System Tools And Registry Viewer");
        MatchResult weakNone = noneMatcher.FuzzySearch("Store", "System Tools And Registry Viewer");
        Assert.True(weakLow.IsThresholdMet);
        Assert.True(weakNone.IsThresholdMet);
        Assert.True(weakNone.Score > 0);
    }

    [Fact]
    public void FuzzySearchBest_Overloads_ReturnHighestScoringCandidate()
    {
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);

        MatchResult best2 = matcher.FuzzySearchBest("Store", "System Tools And Registry", "Microsoft Store");
        Assert.True(best2.IsThresholdMet);
        Assert.Equal(matcher.FuzzySearch("Store", "Microsoft Store").Score, best2.Score);

        MatchResult best3 = matcher.FuzzySearchBest("Store", "System Tools And Registry", "Restore", "Store App");
        Assert.True(best3.IsThresholdMet);
        Assert.Equal(matcher.FuzzySearch("Store", "Store App").Score, best3.Score);

        MatchResult bestArr = matcher.FuzzySearchBest("conectividad", ["", "   ", "mcmsvc", "Servicio de administración de conectividad móvil"]);
        Assert.True(bestArr.IsThresholdMet);
        Assert.Equal(matcher.FuzzySearch("conectividad", "Servicio de administración de conectividad móvil").Score, bestArr.Score);
    }

    [Fact]
    public void FuzzySearch_LongStringsAndManyTokens_DoNotThrowOrReject()
    {
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);

        string longPrefix = string.Join(' ', Enumerable.Range(0, 120).Select(i => $"token{i}"));
        string longCandidate = $"{longPrefix} Conectividad Móvil";

        Assert.True(longCandidate.Length > 512);

        MatchResult result = matcher.FuzzySearch("conectividad movil", longCandidate);
        Assert.True(result.IsThresholdMet);
        Assert.True(result.Score >= (int)SearchPrecision.Regular);
    }

    [Fact]
    public void FuzzySearch_ThreadQueryCache_StaysConsistentAcrossChangingAndLongQueries()
    {
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);

        MatchResult first = matcher.FuzzySearch("store", "Microsoft Store");
        MatchResult second = matcher.FuzzySearch("store", "Store App");
        MatchResult third = matcher.FuzzySearch("settings", "Display Settings");
        MatchResult fourth = matcher.FuzzySearch("store", "Microsoft Store");

        Assert.True(first.IsThresholdMet);
        Assert.True(second.IsThresholdMet);
        Assert.True(third.IsThresholdMet);
        Assert.Equal(first, fourth);

        string longQuery = string.Join(' ', Enumerable.Range(0, 20).Select(i => $"word{i}"));
        Assert.True(longQuery.Length > 64);
        MatchResult longMatch = matcher.FuzzySearch(longQuery, longQuery);
        Assert.True(longMatch.IsThresholdMet);
        Assert.Equal(165, longMatch.Score);
    }

    [Fact]
    public void FuzzySearch_MultiTokenPass2Fallback_DoesNotOverlapClaimedSpan()
    {
        StringMatcher matcher = CreateMatcher(SearchPrecision.Regular);

        // "abc" only appears inside "xyzabc", while "xyzabc" is claimed in Pass 1 (longer token first).
        // "abc" must not reuse the already-claimed characters of "xyzabc".
        MatchResult result = matcher.FuzzySearch("abc xyzabc", "xyzabc");
        Assert.False(result.IsThresholdMet);
    }

    private sealed class FakeSettingsAPI : ISettingsAPI
    {
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event PropertyChangingEventHandler? PropertyChanging { add { } remove { } }

        public void Save() { }
        public bool StartOnSystemStartup { get; set; }
        public bool ShowTaskbarWhenOpened { get; set; }
        public DisplayType Display { get; set; }
        public int DisplayNumber { get; set; }
        public double LastDisplayWidth { get; set; }
        public double LastDisplayHeight { get; set; }
        public DisplayPosition DisplayPosition { get; set; }
        public double CustomDisplayPositionLeft { get; set; }
        public double CustomDisplayPositionTop { get; set; }
        public bool HideOnLostFocus { get; set; }
        public bool ShowHomePage { get; set; }
        public bool AlwaysPreview { get; set; }
        public SearchPrecision QuerySearchPrecision { get; set; } = SearchPrecision.Regular;
        public LastQueryMode LastQueryMode { get; set; }
        public ColorScheme ColorScheme { get; set; }
        public int MaxResultsToShow { get; set; }
        public double WindowWidth { get; set; }
        public double SettingWindowWidth { get; set; }
        public double SettingWindowHeight { get; set; }
        public bool SettingWindowMaximized { get; set; }
        public bool IgnoreHotkeysOnFullscreen { get; set; }
        public Dictionary<string, string> Hotkeys { get; } = [];
        public PluginsSettings PluginSettings { get; } = new();
    }
}

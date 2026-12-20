using System.ComponentModel;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.Core.Text;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.Plugin.Explorer.Search;
using Flow.Launcher.Plugin.Explorer.Search.DirectoryInfo;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Tests.Plugins.Explorer;

public sealed class ExplorerSearchTests : IDisposable
{
    private readonly string _rootDir;
    private readonly StringMatcher _matcher = new(new FakeSettingsAPI());

    public ExplorerSearchTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"FlowExplorerSearchTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_rootDir);

        string docsDir = Path.Combine(_rootDir, "Documents");
        string projectsDir = Path.Combine(_rootDir, "Projects");
        string nestedDir = Path.Combine(docsDir, "SubFolder");

        Directory.CreateDirectory(docsDir);
        Directory.CreateDirectory(projectsDir);
        Directory.CreateDirectory(nestedDir);

        File.WriteAllText(Path.Combine(_rootDir, "my_project_notes.txt"), "top");
        File.WriteAllText(Path.Combine(_rootDir, "readme.md"), "readme");
        File.WriteAllText(Path.Combine(nestedDir, "nested_notes.txt"), "nested");
        File.WriteAllText(Path.Combine(projectsDir, "design_doc.md"), "design");
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDir))
            Directory.Delete(_rootDir, recursive: true);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Search_EmptyOrWhitespace_BrowsesDirectChildrenOnly(string searchPart)
    {
        List<SearchResult> results = DirectoryInfoSearch.Search(
            _rootDir,
            searchPart,
            _matcher,
            TestContext.Current.CancellationToken,
            out bool isRecursive).ToList();

        Assert.False(isRecursive);
        Assert.Equal(4, results.Count);
        Assert.All(results, r => Assert.Equal(0, r.Score));

        // Folders first, then files; no nested entries
        Assert.Equal(ResultType.Folder, results[0].Type);
        Assert.Equal(ResultType.Folder, results[1].Type);
        Assert.Equal(ResultType.File, results[2].Type);
        Assert.Equal(ResultType.File, results[3].Type);
        Assert.DoesNotContain(results, r => Path.GetFileName(r.FullPath) == "nested_notes.txt");
    }

    [Theory]
    [InlineData("notes")]
    [InlineData("txt")]
    [InlineData("mpn")]
    public void Search_NormalQuery_FuzzyMatchesCurrentDirectoryOnly(string searchPart)
    {
        List<SearchResult> results = DirectoryInfoSearch.Search(
            _rootDir,
            searchPart,
            _matcher,
            TestContext.Current.CancellationToken,
            out bool isRecursive).ToList();

        Assert.False(isRecursive);
        SearchResult match = Assert.Single(results);
        Assert.Equal("my_project_notes.txt", Path.GetFileName(match.FullPath));
        Assert.True(match.Score > 0);
    }

    [Fact]
    public void Search_RecursiveQuery_FuzzyMatchesSubdirectoriesAndFiles()
    {
        List<SearchResult> notesResults = DirectoryInfoSearch.Search(
            _rootDir,
            ">notes",
            _matcher,
            TestContext.Current.CancellationToken,
            out bool isRecursiveNotes).ToList();

        Assert.True(isRecursiveNotes);
        Assert.Equal(2, notesResults.Count);
        Assert.Contains(notesResults, r => Path.GetFileName(r.FullPath) == "my_project_notes.txt" && r.Score > 0);
        Assert.Contains(notesResults, r => Path.GetFileName(r.FullPath) == "nested_notes.txt" && r.Score > 0);

        List<SearchResult> spacedResults = DirectoryInfoSearch.Search(
            _rootDir,
            "> nested",
            _matcher,
            TestContext.Current.CancellationToken,
            out bool isRecursiveSpaced).ToList();

        Assert.True(isRecursiveSpaced);
        SearchResult nested = Assert.Single(spacedResults);
        Assert.Equal("nested_notes.txt", Path.GetFileName(nested.FullPath));
        Assert.True(nested.Score > 0);

        List<SearchResult> folderResults = DirectoryInfoSearch.Search(
            _rootDir,
            ">SubFolder",
            _matcher,
            TestContext.Current.CancellationToken,
            out bool isRecursiveFolder).ToList();

        Assert.True(isRecursiveFolder);
        SearchResult subFolder = Assert.Single(folderResults);
        Assert.Equal(ResultType.Folder, subFolder.Type);
        Assert.Equal("SubFolder", Path.GetFileName(subFolder.FullPath));
    }

    [Theory]
    [InlineData(">")]
    [InlineData(">   ")]
    public void Search_BareRecursivePrefix_ReturnsEmpty(string searchPart)
    {
        List<SearchResult> results = DirectoryInfoSearch.Search(
            _rootDir,
            searchPart,
            _matcher,
            TestContext.Current.CancellationToken,
            out bool isRecursive).ToList();

        Assert.True(isRecursive);
        Assert.Empty(results);
    }

    [Theory]
    [InlineData("~", true)]
    [InlineData("~/", true)]
    [InlineData("~\\", true)]
    [InlineData("~/Documents", true)]
    [InlineData("~\\>notes", true)]
    [InlineData("~user", false)]
    [InlineData("C:\\", false)]
    [InlineData("", false)]
    public void IsTildePath_RecognizesHomeAndSubpathsOnly(string search, bool expected)
    {
        Assert.Equal(expected, SearchManager.IsTildePath(search));
    }

    [Theory]
    [InlineData("~", @"C:\Users\Alice", @"C:\Users\Alice\")]
    [InlineData("~", @"C:\Users\Alice\", @"C:\Users\Alice\")]
    [InlineData("~/", @"C:\Users\Alice", @"C:\Users\Alice/")]
    [InlineData("~\\", @"C:\Users\Alice\", @"C:\Users\Alice\")]
    [InlineData("~/Documents", @"C:\Users\Alice", @"C:\Users\Alice/Documents")]
    [InlineData("~\\>notes", @"C:\Users\Alice", @"C:\Users\Alice\>notes")]
    public void ExpandTildePath_ExpandsToProvidedUserProfile(string search, string profilePath, string expected)
    {
        Assert.Equal(expected, SearchManager.ExpandTildePath(search, profilePath));
    }

    [Fact]
    public void TryCreateTildeResult_ExistingDirectory_ReturnsUserProfileFolderResult()
    {
        Result? result = SearchManager.TryCreateTildeResult(_rootDir);

        Assert.NotNull(result);
        string expectedPath = _rootDir + Path.DirectorySeparatorChar;
        Assert.Equal("~", result.Title);
        Assert.Equal(expectedPath, result.SubTitle);
        Assert.Equal(expectedPath, result.CopyText);
        Assert.Equal((true, expectedPath), result.AutocompleteText);

        Assert.Null(SearchManager.TryCreateTildeResult(Path.Combine(_rootDir, "DoesNotExist")));
    }

    [Theory]
    [InlineData("%APPDATA%", true)]
    [InlineData(@"%APPDATA%\FlowLauncher", true)]
    [InlineData(@"C:\%TEMP%\file.txt", true)]
    [InlineData(@"c:\foo %appdata%\", false)]
    [InlineData("%%", false)]
    [InlineData("%a%b%", false)]
    [InlineData("normal search", false)]
    [InlineData("", false)]
    public void HasEnvironmentVar_MatchesOnlyStandalonePercentSegments(string input, bool expected)
    {
        Assert.Equal(expected, EnvironmentVariables.HasEnvironmentVar(input));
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

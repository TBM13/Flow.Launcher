using Flow.Launcher.Core.Text;
using Flow.Launcher.Plugin.Explorer;
using Flow.Launcher.Plugin.Explorer.Search;
using Flow.Launcher.Plugin.Explorer.Search.DirectoryInfo;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Plugins.Explorer;

public sealed class ExplorerSearchTests : IDisposable
{
    private readonly TempDirectory _tempDir = new("FlowExplorerSearchTests");
    private string _rootDir => _tempDir.Path;
    private readonly StringMatcher _matcher = new(SearchPrecision.Regular);

    public ExplorerSearchTests()
    {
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

    public void Dispose() => _tempDir.Dispose();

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

        List<SearchResult> leadingSpaceResults = DirectoryInfoSearch.Search(
            _rootDir,
            " >nested",
            _matcher,
            TestContext.Current.CancellationToken,
            out bool isRecursiveLeadingSpace).ToList();

        Assert.True(isRecursiveLeadingSpace);
        SearchResult leadingSpaceNested = Assert.Single(leadingSpaceResults);
        Assert.Equal("nested_notes.txt", Path.GetFileName(leadingSpaceNested.FullPath));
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
        var context = TestFactory.CreateInitContext();
        var searchManager = new SearchManager(new ResultManager(new Plugin.Explorer.Settings(), context), context);

        Result? result = searchManager.TryCreateTildeResult(_rootDir);

        Assert.NotNull(result);
        string expectedPath = _rootDir + Path.DirectorySeparatorChar;
        Assert.Equal("~", result.Title);
        Assert.Equal(expectedPath, result.SubTitle);
        Assert.Equal(expectedPath, result.CopyText);
        Assert.Equal((true, expectedPath), result.AutocompleteText);

        Assert.Null(searchManager.TryCreateTildeResult(Path.Combine(_rootDir, "DoesNotExist")));
    }

    [Theory]
    [InlineData("%APPDATA%", true)]
    [InlineData(@"%APPDATA%\FlowLauncher", true)]
    [InlineData("%APPDATA%/FlowLauncher", true)]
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

    [Theory]
    [InlineData("%APPDATA%/FlowLauncher", false)]
    [InlineData(@"%APPDATA%\FlowLauncher", false)]
    [InlineData("%%", false)]
    public void IsEnvironmentVariableSearch_RejectsPathsWithForwardOrBackSlashes(string input, bool expected)
    {
        Assert.Equal(expected, EnvironmentVariables.IsEnvironmentVariableSearch(input));
    }
}

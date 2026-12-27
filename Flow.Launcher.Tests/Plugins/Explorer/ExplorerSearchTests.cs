using System.Globalization;
using System.Windows.Input;
using Flow.Launcher.Core.Text;
using Flow.Launcher.Interop.Files;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.Plugin.Explorer;
using Flow.Launcher.Plugin.Explorer.Search;
using Flow.Launcher.Plugin.Explorer.Search.DirectoryInfo;
using Flow.Launcher.Plugin.Explorer.Views;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Plugins.Explorer;

public sealed class ExplorerSearchTests : IDisposable
{
    private readonly TempDirectory _tempDir = new("FlowExplorerSearchTests");
    private string _rootDir => _tempDir.Path;
    private readonly StringMatcher _matcher = new();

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

    [Fact]
    public void GetEnvironmentStringPathSuggestions_HandlesExactPartialAndUnmatchedClosedPercent()
    {
        var context = TestFactory.CreateInitContext();
        var resultManager = new ResultManager(new Plugin.Explorer.Settings(), context);
        Dictionary<string, string> envPaths = new(StringComparer.OrdinalIgnoreCase)
        {
            ["APPDATA"] = @"C:\Users\Alice\AppData\Roaming\",
            ["TEMP"] = @"C:\Users\Alice\AppData\Local\Temp\",
            ["WINDIR"] = @"C:\Windows\"
        };

        // Exact match (case-insensitive)
        List<Result> exact = EnvironmentVariables.GetEnvironmentStringPathSuggestions(
            "%appdata%", envPaths, resultManager, _matcher);
        Result exactResult = Assert.Single(exact);
        Assert.Equal(@"C:\Users\Alice\AppData\Roaming\", exactResult.SubTitle);

        // Closed % that is NOT an exact key must still fuzzy-search the full inner term (not drop its first char)
        List<Result> closedPartial = EnvironmentVariables.GetEnvironmentStringPathSuggestions(
            "%APP%", envPaths, resultManager, _matcher);
        Result closedPartialResult = Assert.Single(closedPartial);
        Assert.Equal("%APPDATA%", closedPartialResult.Title);

        // Single-char closed % must not collapse to empty and return all entries
        List<Result> singleCharClosed = EnvironmentVariables.GetEnvironmentStringPathSuggestions(
            "%z%", envPaths, resultManager, _matcher);
        Assert.Empty(singleCharClosed);

        // Bare "%" returns all entries with AddSelectedCount = false
        List<Result> all = EnvironmentVariables.GetEnvironmentStringPathSuggestions(
            "%", envPaths, resultManager, _matcher);
        Assert.Equal(3, all.Count);
        Assert.All(all, r => Assert.False(r.AddSelectedCount));
    }

    [Fact]
    public void ToReadableSize_FormatsExactUnitBoundaries()
    {
        string one = 1.0.ToString("F2", CultureInfo.CurrentCulture);

        Assert.Equal("0 B", ResultManager.ToReadableSize(0));
        Assert.Equal("1023 B", ResultManager.ToReadableSize(1023));
        Assert.Equal($"{one} KB", ResultManager.ToReadableSize(1024));
        Assert.Equal($"{one} MB", ResultManager.ToReadableSize(1024L * 1024));
        Assert.Equal($"{one} GB", ResultManager.ToReadableSize(1024L * 1024 * 1024));
    }

    [Theory]
    [InlineData(@"C:\Users\Alice\notes.txt", "notes.txt")]
    [InlineData(@"C:\Users\Alice", "Alice")]
    [InlineData(@"C:\Users\Alice\", "Alice")]
    [InlineData(@"C:\", @"C:\")]
    public void GetDisplayName_HandlesTrailingSeparatorsAndDriveRoots(string path, string expected)
    {
        Assert.Equal(expected, ResultManager.GetDisplayName(path));
    }

    [Fact]
    public void GetFileAge_HandlesSingularDayAndMonthYearBoundaries()
    {
        DateTime now = new(2026, 12, 1, 12, 0, 0);

        Assert.Equal("Today", PreviewPanel.GetFileAge(new DateTime(2026, 12, 1, 8, 0, 0), now));
        Assert.Equal("1 day ago", PreviewPanel.GetFileAge(new DateTime(2026, 11, 30, 8, 0, 0), now));
        Assert.Equal("5 days ago", PreviewPanel.GetFileAge(new DateTime(2026, 11, 26, 8, 0, 0), now));

        // 30 days within the same calendar month must not produce "0 months ago"
        Assert.Equal("1 month ago", PreviewPanel.GetFileAge(new DateTime(2026, 1, 1, 0, 0, 0), new DateTime(2026, 1, 31, 12, 0, 0)));

        // 351 days across a year boundary must produce "11 months ago", not "0 years ago"
        Assert.Equal("11 months ago", PreviewPanel.GetFileAge(new DateTime(2025, 12, 15, 0, 0, 0), now));
        Assert.Equal("1 year ago", PreviewPanel.GetFileAge(new DateTime(2025, 12, 1, 0, 0, 0), now));
        Assert.Equal("2 years ago", PreviewPanel.GetFileAge(new DateTime(2024, 12, 1, 0, 0, 0), now));
    }

    [Theory]
    [InlineData(@"C:\Users\Alice\notes.txt", @"C:\Users\Alice", "notes.txt")]
    [InlineData(@"C:\Users\Alice", @"C:\Users", "Alice")]
    [InlineData(@"C:\Users\Alice\", @"C:\Users", "Alice")]
    public void ShellContextMenuSession_TrySplitPath_SplitsFilesAndFolders(string input, string expectedParent, string expectedName)
    {
        Assert.True(ShellContextMenuSession.TrySplitPath(input, out string? parent, out string? name));
        Assert.Equal(expectedParent, parent);
        Assert.Equal(expectedName, name);
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData("C:")]
    public void ShellContextMenuSession_TrySplitPath_ResolvesDriveRootsUnderMyComputer(string input)
    {
        Assert.True(ShellContextMenuSession.TrySplitPath(input, out string? parent, out string? name));
        Assert.StartsWith("::{", parent);
        Assert.Equal(@"C:\", name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"\\server\share")]
    public void ShellContextMenuSession_TrySplitPath_RejectsEmptyAndUncRoots(string input)
    {
        Assert.False(ShellContextMenuSession.TrySplitPath(input, out _, out _));
    }

    [Theory]
    [InlineData(@"C:\Users\Alice\Desktop", true, "")]
    [InlineData(@"C:\Users\Alice\Desktop\", true, "")]
    [InlineData(@"c:\users\alice\desktop\videos", true, "videos")]
    [InlineData(@"C:\Users\Alice\Desktop\videos\clips\", true, @"videos\clips")]
    [InlineData(@"C:\Users\Public\Desktop", true, "")]
    [InlineData(@"C:\Users\Public\Desktop\Sub", true, "Sub")]
    [InlineData(@"C:\Users\Alice\Desktop2", false, null)]
    [InlineData(@"C:\Users\Alice\Videos", false, null)]
    [InlineData("", false, null)]
    public void ShellContextMenuSession_TryGetDesktopRelativePath_MatchesOnlyDesktopAndDescendants(
        string folderPath, bool expectedMatch, string? expectedRelative)
    {
        const string userDesktop = @"C:\Users\Alice\Desktop";
        const string commonDesktop = @"C:\Users\Public\Desktop";

        bool matched = ShellContextMenuSession.TryGetDesktopRelativePath(
            folderPath, userDesktop, commonDesktop, out string? relative);

        Assert.Equal(expectedMatch, matched);
        Assert.Equal(expectedRelative, relative);
    }

    [Theory]
    [InlineData("&Open", "Open", null)]
    [InlineData("Cu&t\tCtrl+X", "Cut", "Ctrl+X")]
    [InlineData("Save && &Exit", "Save & Exit", null)]
    [InlineData("my_file_name", "my_file_name", null)]
    [InlineData("Trailing&", "Trailing", null)]
    public void ShellContextMenuSession_ParseMenuText_StripsMnemonicsAndSplitsGesture(
        string raw, string expectedHeader, string? expectedGesture)
    {
        ShellContextMenuSession.ParseMenuText(raw, out string header, out string? gesture);
        Assert.Equal(expectedHeader, header);
        Assert.Equal(expectedGesture, gesture);
    }

    [Fact]
    public void ShellContextMenuSession_RecoverPorterDuffAlpha_RecoversTransparentOpaqueAndBlendedPixels()
    {
        // Pixel 0: transparent (0x000000 on black, 0xFFFFFF on white)
        // Pixel 1: opaque black (0x000000 on black, 0x000000 on white)
        // Pixel 2: opaque red (0xFF0000 on black, 0xFF0000 on white)
        // Pixel 3: ~50% alpha black (0x000000 on black, 0x808080 on white -> alpha = 127, pr = 0)
        uint[] black = [0x00000000u, 0x00000000u, 0x00FF0000u, 0x00000000u];
        uint[] white = [0x00FFFFFFu, 0x00000000u, 0x00FF0000u, 0x00808080u];
        uint[] output = new uint[4];

        bool anyVisible = ShellContextMenuSession.RecoverPorterDuffAlpha(black, white, output);

        Assert.True(anyVisible);
        Assert.Equal(0u, output[0]);
        Assert.Equal(0xFF000000u, output[1]);
        Assert.Equal(0xFFFF0000u, output[2]);
        Assert.Equal(127u, output[3] >> 24);
        Assert.Equal(0u, output[3] & 0x00FFFFFFu);
    }

    [Fact]
    public void ShellContextMenuSession_CreateOnTempFile_ExtractsShellItemsAndDisposesCleanly()
    {
        string testFile = Path.Combine(_rootDir, "readme.md");

        StaThreadHelper.Run(() =>
        {
            using ShellContextMenuSession? session = ShellContextMenuSession.Create(testFile, showExtendedMenu: false);

            Assert.NotNull(session);
            Assert.NotEmpty(session.Items);

            // Standard Windows file context menus should include non-separator actionable items with verbs
            List<ShellMenuItem> actionable = session.Items.Where(i => !i.IsSeparator).ToList();
            Assert.NotEmpty(actionable);
            Assert.Contains(actionable, i => string.Equals(session.TryGetVerb(i.CommandId), "properties", StringComparison.OrdinalIgnoreCase));

            // Exercising a lazy submenu (if present) should not throw
            ShellMenuItem? firstSubMenu = actionable.FirstOrDefault(i => i.HasSubMenu);
            if (firstSubMenu is not null)
            {
                IReadOnlyList<ShellMenuItem> subItems = session.GetSubMenuItems(firstSubMenu.SubMenuHandle, firstSubMenu.SubMenuPosition);
                Assert.NotNull(subItems);
            }
        });
    }

    [Theory]
    [InlineData(".exe", true)]
    [InlineData(".EXE", true)]
    [InlineData(".bat", true)]
    [InlineData(".cmd", true)]
    [InlineData(".msc", true)]
    [InlineData(".cpl", true)]
    [InlineData(".lnk", true)]
    [InlineData(".txt", false)]
    [InlineData(".mp4", false)]
    [InlineData("exe", false)]
    [InlineData("", false)]
    public void FileHelper_CanRunAsAdministrator_MatchesOnlyRunAsCapableExtensions(string ext, bool expected)
    {
        Assert.Equal(expected, FileHelper.CanRunAsAdministrator(ext));
    }

    [Fact]
    public void ResolveShellInputGestureText_MapsOpenCopyCopyAsPathAndRunAsVerbsLanguageIndependently()
    {
        FakeHotkeyAPI hotkeys = new();
        hotkeys.AssignedHotkeys[CoreHotkeyIds.CopyAlternativeId] = new Hotkey(Key.C, ModifierKeys.Control | ModifierKeys.Shift);
        hotkeys.AssignedHotkeys[Plugin.Explorer.Main.RunAsAdministratorHotkeyId] = new Hotkey(Key.Return, ModifierKeys.Control | ModifierKeys.Shift);
        var context = TestFactory.CreateInitContext(hotkeys: hotkeys);
        var resultManager = new ResultManager(new Plugin.Explorer.Settings(), context);

        Assert.Equal("Enter", resultManager.ResolveShellInputGestureText("open", null));
        Assert.Equal("Enter", resultManager.ResolveShellInputGestureText("OPEN", null));
        Assert.Equal("Ctrl+C", resultManager.ResolveShellInputGestureText("copy", null));
        Assert.Equal("Ctrl+C", resultManager.ResolveShellInputGestureText("COPY", null));
        Assert.Equal("Ctrl+Shift+C", resultManager.ResolveShellInputGestureText("copyaspath", null));
        Assert.Equal("Ctrl+Shift+C", resultManager.ResolveShellInputGestureText("COPYASPATH", null));
        Assert.Equal("Ctrl+Shift+Enter", resultManager.ResolveShellInputGestureText("runas", null, canRunAsAdmin: true));
        Assert.Equal("Ctrl+Shift+Enter", resultManager.ResolveShellInputGestureText("RUNAS", null, canRunAsAdmin: true));
        Assert.Null(resultManager.ResolveShellInputGestureText("runas", null, canRunAsAdmin: false));
        Assert.Equal("Del", resultManager.ResolveShellInputGestureText("delete", "Del"));
        Assert.Null(resultManager.ResolveShellInputGestureText("properties", null));
        Assert.Null(resultManager.ResolveShellInputGestureText(null, null));

        // Rebinding or clearing CopyAlternative and RunAsAdministrator updates or falls back cleanly
        hotkeys.AssignedHotkeys[CoreHotkeyIds.CopyAlternativeId] = new Hotkey(Key.P, ModifierKeys.Alt);
        Assert.Equal("Alt+P", resultManager.ResolveShellInputGestureText("copyaspath", null));

        hotkeys.AssignedHotkeys.Remove(CoreHotkeyIds.CopyAlternativeId);
        Assert.Null(resultManager.ResolveShellInputGestureText("copyaspath", null));
        Assert.Equal("Fallback", resultManager.ResolveShellInputGestureText("copyaspath", "Fallback"));

        hotkeys.AssignedHotkeys[Plugin.Explorer.Main.RunAsAdministratorHotkeyId] = new Hotkey(Key.A, ModifierKeys.Alt);
        Assert.Equal("Alt+A", resultManager.ResolveShellInputGestureText("runas", null, canRunAsAdmin: true));

        hotkeys.AssignedHotkeys.Remove(Plugin.Explorer.Main.RunAsAdministratorHotkeyId);
        Assert.Null(resultManager.ResolveShellInputGestureText("runas", null, canRunAsAdmin: true));

        // Built-in Enter remains the displayed primary gesture even when an extra OpenResult shortcut is configured
        hotkeys.AssignedHotkeys[CoreHotkeyIds.OpenResultId] = new Hotkey(Key.O, ModifierKeys.Control);
        Assert.Equal("Enter", resultManager.ResolveShellInputGestureText("open", null));
    }

    [Fact]
    public void LoadShellContextMenu_AssignsFlowHotkeysToOpenCopyCopyAsPathAndRunAsItems()
    {
        string testFile = Path.Combine(_rootDir, "readme.md");
        string testBat = Path.Combine(_rootDir, "tool.bat");
        File.WriteAllText(testBat, "@echo off");

        FakeHotkeyAPI hotkeys = new();
        hotkeys.AssignedHotkeys[CoreHotkeyIds.OpenResultId] = new Hotkey(Key.Return);
        hotkeys.AssignedHotkeys[CoreHotkeyIds.CopyAlternativeId] = new Hotkey(Key.C, ModifierKeys.Control | ModifierKeys.Shift);
        hotkeys.AssignedHotkeys[Plugin.Explorer.Main.RunAsAdministratorHotkeyId] = new Hotkey(Key.Return, ModifierKeys.Control | ModifierKeys.Shift);
        var context = TestFactory.CreateInitContext(hotkeys: hotkeys);
        var resultManager = new ResultManager(new Plugin.Explorer.Settings(), context);

        StaThreadHelper.Run(() =>
        {
            IEnumerable<ContextMenuItem> raw = resultManager.LoadShellContextMenu(
                testFile, new ActionContext { ResultPosition = default, ShowExtendedContextMenu = true });

            using (raw as IDisposable)
            {
                List<ContextMenuItem> items = [.. raw];
                Assert.Contains(items, i => i.InputGestureText == "Enter");
                Assert.Contains(items, i => i.InputGestureText == "Ctrl+C");
                Assert.Contains(items, i => i.InputGestureText == "Ctrl+Shift+C");
                Assert.DoesNotContain(items, i => i.InputGestureText == "Ctrl+Shift+Enter");
            }

            IEnumerable<ContextMenuItem> batRaw = resultManager.LoadShellContextMenu(
                testBat, new ActionContext { ResultPosition = default, ShowExtendedContextMenu = false });

            using (batRaw as IDisposable)
            {
                List<ContextMenuItem> batItems = [.. batRaw];
                Assert.Contains(batItems, i => i.InputGestureText == "Ctrl+Shift+Enter");
            }
        });
    }

    [Theory]
    [InlineData("open", "Abrir", "verb:open")]
    [InlineData("  copy  ", "Copy", "verb:copy")]
    [InlineData(null, "NanaZip", "header:NanaZip")]
    [InlineData("   ", "Transmitir en dispositivo", "header:Transmitir en dispositivo")]
    public void GetContextMenuItemKey_PrefersCanonicalVerbAndFallsBackToHeader(
        string? verb, string header, string expected)
    {
        Assert.Equal(expected, ResultManager.GetContextMenuItemKey(verb, header));
    }

    [Fact]
    public void ToggleHiddenContextMenuItem_PersistsCaseInsensitively()
    {
        FakeStorageAPI storage = new();
        Plugin.Explorer.Settings settings = new();
        var context = TestFactory.CreateInitContext(storage: storage);
        var resultManager = new ResultManager(settings, context);

        Assert.False(resultManager.IsContextMenuItemHidden("verb:copy"));

        Assert.True(resultManager.ToggleHiddenContextMenuItem("verb:copy"));
        Assert.True(resultManager.IsContextMenuItemHidden("VERB:COPY"));
        Assert.Equal(["verb:copy"], settings.HiddenContextMenuItems);
        Assert.Equal(1, storage.SaveSettingsCalls);

        Assert.False(resultManager.ToggleHiddenContextMenuItem("VERB:COPY"));
        Assert.False(resultManager.IsContextMenuItemHidden("verb:copy"));
        Assert.Empty(settings.HiddenContextMenuItems);
        Assert.Equal(2, storage.SaveSettingsCalls);
    }

    [Fact]
    public void LoadShellContextMenu_ExtendedMenuProvidesLazyCustomizeSubmenuAndFiltersHiddenItems()
    {
        string testFile = Path.Combine(_rootDir, "readme.md");
        FakeStorageAPI storage = new();
        Plugin.Explorer.Settings settings = new();
        var context = TestFactory.CreateInitContext(storage: storage);
        var resultManager = new ResultManager(settings, context);

        StaThreadHelper.Run(() =>
        {
            // Normal context menu should not include "Customize menu"
            IEnumerable<ContextMenuItem> normalRaw = resultManager.LoadShellContextMenu(
                testFile, new ActionContext { ResultPosition = default, ShowExtendedContextMenu = false });
            List<ContextMenuItem> normalItems;
            using (normalRaw as IDisposable)
                normalItems = [.. normalRaw];

            Assert.DoesNotContain(normalItems, i => i.Header == "Customize menu");
            int initialNormalActionCount = normalItems.Count(i => !i.IsSeparator);
            Assert.True(initialNormalActionCount > 0);

            // Extended context menu appends a lazy "Customize menu" submenu
            IEnumerable<ContextMenuItem> extendedRaw = resultManager.LoadShellContextMenu(
                testFile, new ActionContext { ResultPosition = default, ShowExtendedContextMenu = true });
            List<ContextMenuItem> extendedItems;
            using (extendedRaw as IDisposable)
            {
                extendedItems = [.. extendedRaw];

                ContextMenuItem customize = Assert.Single(extendedItems, i => i.Header == "Customize menu");
                Assert.True(customize.IsExtendedOnly);
                Assert.NotNull(customize.LazySubItems);

                IReadOnlyList<ContextMenuItem> customizeEntries = customize.LazySubItems();
                List<ContextMenuItem> checkableEntries = customizeEntries.Where(i => !i.IsSeparator).ToList();
                Assert.NotEmpty(checkableEntries);
                Assert.All(checkableEntries, e =>
                {
                    Assert.True(e.IsCheckable);
                    Assert.True(e.IsChecked);
                    Assert.True(e.StaysOpenOnClick);
                });

                // Toggle the first item (hide it) — action returns false so main window stays open
                ContextMenuItem firstEntry = checkableEntries[0];
                string hiddenHeader = firstEntry.Header;
                Assert.NotNull(firstEntry.Action);
                Assert.False(firstEntry.Action(new ActionContext { ResultPosition = default }));
                Assert.Single(settings.HiddenContextMenuItems);
                Assert.Equal(1, storage.SaveSettingsCalls);

                // Subsequent normal menu hides that item
                IEnumerable<ContextMenuItem> filteredNormalRaw = resultManager.LoadShellContextMenu(
                    testFile, new ActionContext { ResultPosition = default, ShowExtendedContextMenu = false });
                List<ContextMenuItem> filteredNormal;
                using (filteredNormalRaw as IDisposable)
                    filteredNormal = [.. filteredNormalRaw];

                Assert.DoesNotContain(filteredNormal, i => i.Header == hiddenHeader);
                Assert.Equal(initialNormalActionCount - 1, filteredNormal.Count(i => !i.IsSeparator));

                // Subsequent extended menu hides it from top-level, but still shows it unchecked in Customize menu
                IEnumerable<ContextMenuItem> filteredExtendedRaw = resultManager.LoadShellContextMenu(
                    testFile, new ActionContext { ResultPosition = default, ShowExtendedContextMenu = true });
                using (filteredExtendedRaw as IDisposable)
                {
                    List<ContextMenuItem> filteredExtended = [.. filteredExtendedRaw];
                    Assert.DoesNotContain(filteredExtended, i => i.Header == hiddenHeader);

                    ContextMenuItem customizeAfter = Assert.Single(filteredExtended, i => i.Header == "Customize menu");
                    IReadOnlyList<ContextMenuItem> entriesAfter = customizeAfter.LazySubItems!();
                    ContextMenuItem toggledEntry = Assert.Single(entriesAfter, i => !i.IsSeparator && i.Header == hiddenHeader);
                    Assert.False(toggledEntry.IsChecked);

                    // Toggle it back on (unhide)
                    Assert.False(toggledEntry.Action!(new ActionContext { ResultPosition = default }));
                    Assert.Empty(settings.HiddenContextMenuItems);
                    Assert.Equal(2, storage.SaveSettingsCalls);
                }
            }
        });
    }

    [Fact]
    public void PluginMetadata_HasDefaultActionKeywordAndGlobalQueryEnabled()
    {
        Assert.True(Plugin.Explorer.PluginMetadataDefinition.Metadata.GlobalQueryEnabled);
        Assert.Equal(["exp"], Plugin.Explorer.PluginMetadataDefinition.Metadata.ActionKeywords);
    }

    [Theory]
    [InlineData(@"C:\", "OS", "OS (C:)", "OS (C:)")]
    [InlineData(@"C:\", null, "Local Disk (C:)", "Local Disk (C:)")]
    [InlineData(@"d:\", "Games", null, "Games (D:)")]
    [InlineData(@"e:", "", null, @"E:\")]
    [InlineData(@"f:\", null, "   ", @"F:\")]
    public void FormatDriveTitle_PrefersShellDisplayNameThenVolumeLabelThenPath(
        string path, string? volumeLabel, string? shellDisplayName, string expected)
    {
        Assert.Equal(expected, ResultManager.FormatDriveTitle(path, volumeLabel, shellDisplayName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SearchAsync_ActionKeywordWithEmptySearch_ListsAllDrives(string search)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DriveEntry[] drives =
        [
            new(@"C:\", "Local Disk (C:)", "120.00 GB free of 500.00 GB"),
            new(@"D:\", "Games (D:)", "400.00 GB free of 1.00 TB"),
            new(@"E:\", "DVD RW Drive (E:)", string.Empty)
        ];

        var context = TestFactory.CreateInitContext();
        var searchManager = new SearchManager(
            new ResultManager(new Plugin.Explorer.Settings(), context),
            context,
            () => drives);

        Query query = TestFactory.CreateQuery(search, actionKeyword: "exp");
        List<Result> results = await searchManager.SearchAsync(query, ct).ToListAsync(ct);

        Assert.Equal(3, results.Count);
        Assert.Equal(["Local Disk (C:)", "Games (D:)", "DVD RW Drive (E:)"], results.Select(static r => r.Title));
        Assert.Equal(["120.00 GB free of 500.00 GB", "400.00 GB free of 1.00 TB", string.Empty], results.Select(static r => r.SubTitle));
        Assert.Equal([@"C:\", @"D:\", @"E:\"], results.Select(static r => r.CopyText));
        Assert.Equal([@"C:\", @"D:\", @"E:\"], results.Select(static r => r.IconOrGlyph));
        Assert.All(results, r =>
        {
            Assert.Equal(0, r.Score);
            Assert.False(r.AddSelectedCount);
            Assert.Equal((true, r.CopyText), r.AutocompleteText);
            SearchResult contextData = Assert.IsType<SearchResult>(r.ContextData);
            Assert.Equal(ResultType.Volume, contextData.Type);
            Assert.Equal(r.CopyText, contextData.FullPath);
        });
    }

    [Fact]
    public async Task SearchAsync_ActionKeywordWithSearchTerm_FiltersDrivesByTitleAndLetter()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DriveEntry[] drives =
        [
            new(@"C:\", "Local Disk (C:)", "120.00 GB free of 500.00 GB"),
            new(@"D:\", "Code (D:)", "400.00 GB free of 1.00 TB"),
            new(@"F:\", "Games (F:)", "200.00 GB free of 1.00 TB")
        ];

        var context = TestFactory.CreateInitContext();
        var searchManager = new SearchManager(
            new ResultManager(new Plugin.Explorer.Settings(), context),
            context,
            () => drives);

        // Drive letter prefix ranks C:\ highest even when another drive label starts with 'C'
        List<Result> letterResults = await searchManager
            .SearchAsync(TestFactory.CreateQuery("c", actionKeyword: "exp"), ct)
            .ToListAsync(ct);
        Result topC = letterResults.OrderByDescending(static r => r.Score).First();
        Assert.Equal("Local Disk (C:)", topC.Title);
        Assert.All(letterResults, r =>
        {
            Assert.True(r.Score > 0);
            Assert.True(r.AddSelectedCount);
        });

        // Drive letter with colon matches only that drive
        List<Result> colonResults = await searchManager
            .SearchAsync(TestFactory.CreateQuery("f:", actionKeyword: "exp"), ct)
            .ToListAsync(ct);
        Result fDrive = Assert.Single(colonResults);
        Assert.Equal("Games (F:)", fDrive.Title);
        Assert.Equal((true, @"F:\"), fDrive.AutocompleteText);

        // Volume label match
        List<Result> labelResults = await searchManager
            .SearchAsync(TestFactory.CreateQuery("games", actionKeyword: "exp"), ct)
            .ToListAsync(ct);
        Assert.Equal("Games (F:)", Assert.Single(labelResults).Title);

        // Bare backslash does not spuriously match drives
        List<Result> slashResults = await searchManager
            .SearchAsync(TestFactory.CreateQuery(@"\", actionKeyword: "exp"), ct)
            .ToListAsync(ct);
        Assert.Empty(slashResults);
    }

    [Theory]
    [InlineData("")]
    [InlineData("c")]
    [InlineData("games")]
    public async Task SearchAsync_GlobalQuery_DoesNotListOrFilterDrives(string search)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DriveEntry[] drives = [new(@"C:\", "Local Disk (C:)", "120.00 GB free of 500.00 GB")];

        var context = TestFactory.CreateInitContext();
        var searchManager = new SearchManager(
            new ResultManager(new Plugin.Explorer.Settings(), context),
            context,
            () => drives);

        List<Result> results = await searchManager
            .SearchAsync(TestFactory.CreateQuery(search, actionKeyword: string.Empty), ct)
            .ToListAsync(ct);

        Assert.Empty(results);
    }

    [Fact]
    public async Task SearchAsync_ActionKeywordWithFullDirectoryPath_BrowsesDirectoryNormally()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DriveEntry[] drives = [new(@"C:\", "Local Disk (C:)", "120.00 GB free of 500.00 GB")];

        var context = TestFactory.CreateInitContext();
        var searchManager = new SearchManager(
            new ResultManager(new Plugin.Explorer.Settings(), context),
            context,
            () => drives);

        Query query = TestFactory.CreateQuery(_rootDir + Path.DirectorySeparatorChar, actionKeyword: "exp");
        List<Result> results = await searchManager.SearchAsync(query, ct).ToListAsync(ct);

        Assert.Equal("Open in Default File Manager", results[0].Title);
        Assert.Contains(results, r => r.Title == "Documents");
        Assert.Contains(results, r => r.Title == "readme.md");
    }

    [Fact]
    public void GetDrives_ReturnsRealSystemDrivesWithDisplayNames()
    {
        List<DriveEntry> drives = [.. ResultManager.GetDrives()];

        Assert.NotEmpty(drives);
        string systemRoot = Path.GetPathRoot(Environment.SystemDirectory)!.ToUpperInvariant();
        DriveEntry systemDrive = Assert.Single(drives, d => d.Path == systemRoot);
        Assert.False(string.IsNullOrWhiteSpace(systemDrive.Title));
        Assert.Contains(systemRoot.TrimEnd('\\'), systemDrive.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("free of", systemDrive.SubTitle, StringComparison.Ordinal);
    }
}

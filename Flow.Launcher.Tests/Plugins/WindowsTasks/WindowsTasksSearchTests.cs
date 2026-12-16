using System.ComponentModel;
using System.Windows.Input;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.Core.Text;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.Plugin.WindowsTasks;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.Tests.Plugins.WindowsTasks;

public class WindowsTasksSearchTests
{
    private readonly StringMatcher _matcher = new(new FakeSettingsAPI());
    private readonly Main.TaskSnapshot _snapshot = BuildTestSnapshot();

    private static Main.TaskSnapshot BuildTestSnapshot()
    {
        Main.TaskEntry winUpdate = new("WindowsUpdate", @"\Microsoft\Windows\WindowsUpdate", @"\Microsoft\Windows", Enabled: true, "State: Ready");
        Main.TaskEntry telemetry = new("Telemetry", @"\Microsoft\Windows\Telemetry", @"\Microsoft\Windows", Enabled: false, "State: Disabled");
        Main.TaskFolderEntry windowsFolder = new("Windows", @"\Microsoft\Windows", [], [winUpdate, telemetry]);

        Main.TaskEntry edgeUpdate = new("EdgeUpdateTask", @"\Microsoft\EdgeUpdateTask", @"\Microsoft", Enabled: true, "State: Ready");
        Main.TaskFolderEntry microsoftFolder = new("Microsoft", @"\Microsoft", [windowsFolder], [edgeUpdate]);

        Main.TaskEntry rootCleanup = new("RootCleanup", @"\RootCleanup", @"\", Enabled: true, "State: Ready");
        Main.TaskEntry rootUpdate = new("RootUpdate", @"\RootUpdate", @"\", Enabled: false, "State: Disabled");
        Main.TaskFolderEntry rootFolder = new("", @"\", [microsoftFolder], [rootCleanup, rootUpdate]);

        Dictionary<string, Main.TaskFolderEntry> byPath = new(StringComparer.OrdinalIgnoreCase)
        {
            [rootFolder.Path] = rootFolder,
            [microsoftFolder.Path] = microsoftFolder,
            [windowsFolder.Path] = windowsFolder,
        };

        return new Main.TaskSnapshot(rootFolder, byPath);
    }

    private List<Result> RunExecuteQuery(string rawSearch) =>
        Main.ExecuteQuery(Main.ParseQuery(rawSearch), _snapshot, _matcher, TestContext.Current.CancellationToken).ToList();

    [Theory]
    [InlineData("", "", "", true, false)]
    [InlineData("   ", "", "", true, false)]
    [InlineData("\\", "", "", true, false)]
    [InlineData("/", "", "", true, false)]
    [InlineData("\\Microsoft\\", "\\Microsoft", "", true, false)]
    [InlineData("\\Microsoft\\   ", "\\Microsoft", "", true, false)]
    [InlineData("win", "", "win", false, false)]
    [InlineData("\\win", "", "win", false, false)]
    [InlineData("\\Microsoft\\win", "\\Microsoft", "win", false, false)]
    [InlineData(">", "", "", false, true)]
    [InlineData("\\>", "", "", false, true)]
    [InlineData("\\Microsoft\\>", "\\Microsoft", "", false, true)]
    [InlineData(">update", "", "update", false, true)]
    [InlineData("\\>update", "", "update", false, true)]
    [InlineData("\\Microsoft\\>update", "\\Microsoft", "update", false, true)]
    [InlineData("/Microsoft/>update", "\\Microsoft", "update", false, true)]
    public void ParseQuery_ParsesFolderSearchBrowseAndRecursiveModes(
        string rawSearch,
        string expectedFolderPath,
        string expectedSearchTerm,
        bool expectedIsBrowse,
        bool expectedIsRecursive)
    {
        Main.ParsedTaskQuery parsed = Main.ParseQuery(rawSearch);

        Assert.Equal(expectedFolderPath, parsed.FolderPath);
        Assert.Equal(expectedSearchTerm, parsed.SearchTerm);
        Assert.Equal(expectedIsBrowse, parsed.IsBrowse);
        Assert.Equal(expectedIsRecursive, parsed.IsRecursive);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\\")]
    public void ExecuteQuery_BrowseRoot_ReturnsDirectChildrenOnly(string rawSearch)
    {
        List<Result> results = RunExecuteQuery(rawSearch);

        Assert.Equal(3, results.Count);
        Assert.All(results, r =>
        {
            Assert.Equal(0, r.Score);
            Assert.False(r.AddSelectedCount);
        });

        Assert.Equal("Microsoft", results[0].Title);
        Assert.Equal(string.Empty, results[0].SubTitle);
        Assert.Equal("RootCleanup", results[1].Title);
        Assert.Equal("State: Ready", results[1].SubTitle);
        Assert.Equal("RootUpdate", results[2].Title);
        Assert.Equal("State: Disabled", results[2].SubTitle);
    }

    [Theory]
    [InlineData("\\Microsoft\\")]
    [InlineData("Microsoft\\")]
    public void ExecuteQuery_BrowseSubfolder_ReturnsDirectChildrenOnly(string rawSearch)
    {
        List<Result> results = RunExecuteQuery(rawSearch);

        Assert.Equal(2, results.Count);
        Assert.Equal("Windows", results[0].Title);
        Assert.Equal("EdgeUpdateTask", results[1].Title);
        Assert.All(results, r =>
        {
            Assert.Equal(0, r.Score);
            Assert.False(r.AddSelectedCount);
        });
    }

    [Fact]
    public void ExecuteQuery_NormalSearch_MatchesCurrentFolderOnly()
    {
        List<Result> rootUpdateResults = RunExecuteQuery("update");
        Result rootMatch = Assert.Single(rootUpdateResults);
        Assert.Equal("RootUpdate", rootMatch.Title);
        Assert.Equal("State: Disabled", rootMatch.SubTitle);
        Assert.True(rootMatch.Score > 0);
        Assert.True(rootMatch.AddSelectedCount);

        List<Result> microsoftWinResults = RunExecuteQuery(@"\Microsoft\win");
        Result msMatch = Assert.Single(microsoftWinResults);
        Assert.Equal("Windows", msMatch.Title);
        Assert.Equal(string.Empty, msMatch.SubTitle);
        Assert.True(msMatch.Score > 0);
        Assert.True(msMatch.AddSelectedCount);
    }

    [Theory]
    [InlineData(">update")]
    [InlineData("\\>update")]
    public void ExecuteQuery_RecursiveFromRoot_MatchesNestedEntriesWithFullPathSubtitle(string rawSearch)
    {
        List<Result> results = RunExecuteQuery(rawSearch);

        Assert.Equal(3, results.Count);
        Assert.Contains(results, r => r.Title == "RootUpdate" && r.SubTitle == @"\RootUpdate");
        Assert.Contains(results, r => r.Title == "EdgeUpdateTask" && r.SubTitle == @"\Microsoft\EdgeUpdateTask");
        Assert.Contains(results, r => r.Title == "WindowsUpdate" && r.SubTitle == @"\Microsoft\Windows\WindowsUpdate");
        Assert.All(results, r =>
        {
            Assert.True(r.Score > 0);
            Assert.True(r.AddSelectedCount);
        });
    }

    [Fact]
    public void ExecuteQuery_RecursiveFromSubfolder_ScopesToSubtree()
    {
        List<Result> results = RunExecuteQuery(@"\Microsoft\>update");

        Assert.Equal(2, results.Count);
        Assert.Contains(results, r => r.Title == "EdgeUpdateTask" && r.SubTitle == @"\Microsoft\EdgeUpdateTask");
        Assert.Contains(results, r => r.Title == "WindowsUpdate" && r.SubTitle == @"\Microsoft\Windows\WindowsUpdate");
        Assert.DoesNotContain(results, r => r.Title == "RootUpdate");
    }

    [Theory]
    [InlineData(">")]
    [InlineData("\\Microsoft\\>")]
    [InlineData("\\NonExistent\\")]
    [InlineData("\\NonExistent\\>update")]
    public void ExecuteQuery_BareRecursiveOrMissingFolder_ReturnsEmpty(string rawSearch)
    {
        Assert.Empty(RunExecuteQuery(rawSearch));
    }

    [Fact]
    public async Task LoadContextMenusAsync_TaskEntry_ReturnsEnableOrDisableAction()
    {
        Main plugin = new();
        ActionContext ctx = new()
        {
            PressedKeys = new FakePressedKeys(),
            ResultPosition = default
        };

        Result enabledResult = new()
        {
            Title = "WindowsUpdate",
            ContextData = new Main.TaskEntry("WindowsUpdate", @"\Microsoft\Windows\WindowsUpdate", @"\Microsoft\Windows", Enabled: true, "State: Ready")
        };

        List<Result> enabledMenus = [];
        await foreach (Result item in plugin.LoadContextMenusAsync(enabledResult, ctx, TestContext.Current.CancellationToken))
            enabledMenus.Add(item);

        Result disableMenu = Assert.Single(enabledMenus);
        Assert.Equal("Disable", disableMenu.Title);

        Result disabledResult = new()
        {
            Title = "Telemetry",
            ContextData = new Main.TaskEntry("Telemetry", @"\Microsoft\Windows\Telemetry", @"\Microsoft\Windows", Enabled: false, "State: Disabled")
        };

        List<Result> disabledMenus = [];
        await foreach (Result item in plugin.LoadContextMenusAsync(disabledResult, ctx, TestContext.Current.CancellationToken))
            disabledMenus.Add(item);

        Result enableMenu = Assert.Single(disabledMenus);
        Assert.Equal("Enable", enableMenu.Title);
    }

    private sealed class FakePressedKeys : IPressedKeys
    {
        public int PressedCount => 0;
        public int PressedModifiersCount => 0;
        public bool AltPressed => false;
        public bool CtrlPressed => false;
        public bool ShiftPressed => false;
        public bool WindowsPressed => false;
        public bool IsKeyPressed(Key key) => false;
        public bool IsModifierPressed(ModifierKeys modifiers) => false;
        public bool OnlyKeyPressed(Key key) => false;
        public bool OnlyModifiersPressed(ModifierKeys modifiers) => false;
        public Hotkey ToHotkey() => default;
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

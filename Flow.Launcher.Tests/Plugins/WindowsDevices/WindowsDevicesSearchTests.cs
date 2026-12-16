using System.ComponentModel;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.Core.Text;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.Interop.Hardware;
using Flow.Launcher.Plugin.WindowsDevices;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Tests.Plugins.WindowsDevices;

public class WindowsDevicesSearchTests
{
    private readonly StringMatcher _matcher = new(new FakeSettingsAPI());
    private readonly Main _plugin = new();
    private readonly Main.DeviceViewSnapshot _snapshot;

    public WindowsDevicesSearchTests()
    {
        DeviceClassInfo displayClass = new(
            Guid.Parse("4d36e968-e325-11ce-bfc1-08002be10318"),
            "Display adapters",
            DeviceClassInfo.DefaultIconPath,
            isNoDisplayClass: false);
        DeviceClassInfo soundClass = new(
            Guid.Parse("4d36e96c-e325-11ce-bfc1-08002be10318"),
            "Sound, video and game controllers",
            DeviceClassInfo.DefaultIconPath,
            isNoDisplayClass: false);
        DeviceClassInfo ideClass = new(
            Guid.Parse("4d36e96a-e325-11ce-bfc1-08002be10318"),
            "IDE ATA/ATAPI controllers",
            DeviceClassInfo.DefaultIconPath,
            isNoDisplayClass: false);

        DeviceInfo[] devices =
        [
            CreateDevice("PCI\\NVIDIA_4090", "NVIDIA GeForce RTX 4090", displayClass),
            CreateDevice("PCI\\INTEL_UHD", "Intel UHD Graphics", displayClass),
            CreateDevice("HDAUDIO\\REALTEK", "Realtek High Definition Audio", soundClass),
            CreateDevice("PCI\\INTEL_SATA", "Intel Serial ATA Controller", ideClass),
        ];

        List<Main.DeviceEntry> entries = devices
            .Select(d => new Main.DeviceEntry(d, _plugin.CreateDeviceResult(d)))
            .ToList();

        _snapshot = Main.BuildViewSnapshot(entries);
    }

    private static DeviceInfo CreateDevice(string instanceId, string name, DeviceClassInfo deviceClass) =>
        new(
            instanceId,
            name,
            manufacturer: null,
            locationInfo: null,
            deviceClass,
            DeviceClassInfo.DefaultIconPath,
            isPresent: true,
            status: default,
            problem: default,
            problemText: null);

    private static Query CreateQuery(string search, string actionKeyword = "dev") => new()
    {
        OriginalQuery = string.IsNullOrEmpty(actionKeyword) ? search : $"{actionKeyword} {search}".TrimEnd(),
        Search = search,
        ActionKeyword = actionKeyword,
        IsHomeQuery = false,
        IsReQuery = false
    };

    private List<Result> RunQuery(string search, string actionKeyword = "dev") =>
        _plugin.ExecuteQuery(CreateQuery(search, actionKeyword), _snapshot, _matcher, TestContext.Current.CancellationToken).ToList();

    [Fact]
    public void ExecuteQuery_EmptyActionKeywordSearch_ListsAllCategories()
    {
        List<Result> results = RunQuery("");

        Assert.Equal(3, results.Count);
        Assert.All(results, r =>
        {
            Assert.Equal(0, r.Score);
            Assert.False(r.AddSelectedCount);
            Assert.IsType<DeviceClassInfo>(r.ContextData);
        });
    }

    [Fact]
    public void ExecuteQuery_NormalRootSearch_MatchesCategoriesOnly()
    {
        List<Result> categoryMatch = RunQuery("display");
        Result single = Assert.Single(categoryMatch);
        Assert.Equal("Display adapters", single.Title);
        Assert.True(single.Score > 0);
        Assert.True(single.AddSelectedCount);
        Assert.IsType<DeviceClassInfo>(single.ContextData);

        // Device-only terms must not match during non-recursive root search
        Assert.Empty(RunQuery("nvidia"));
        Assert.Empty(RunQuery("audio"));
    }

    [Fact]
    public void ExecuteQuery_RecursiveRootSearch_MatchesCategoriesAndDevices()
    {
        List<Result> nvidiaResults = RunQuery(">nvidia");
        Result nvidia = Assert.Single(nvidiaResults);
        Assert.Equal("NVIDIA GeForce RTX 4090", nvidia.Title);
        Assert.True(nvidia.Score > 0);
        Assert.True(nvidia.AddSelectedCount);

        List<Result> audioResults = RunQuery(">audio");
        Result audio = Assert.Single(audioResults);
        Assert.Equal("Realtek High Definition Audio", audio.Title);
        Assert.True(audio.Score > 0);
        Assert.True(audio.AddSelectedCount);

        List<Result> displayResults = RunQuery(">display");
        Result display = Assert.Single(displayResults);
        Assert.Equal("Display adapters", display.Title);
        Assert.IsType<DeviceClassInfo>(display.ContextData);
    }

    [Theory]
    [InlineData(">")]
    [InlineData(">   ")]
    public void ExecuteQuery_BareRecursivePrefix_ReturnsEmpty(string search)
    {
        Assert.Empty(RunQuery(search));
    }

    [Fact]
    public void ExecuteQuery_CategoryBrowseAndSearch_BehavesCorrectly()
    {
        List<Result> browse = RunQuery("Display adapters/");
        Assert.Equal(2, browse.Count);
        Assert.All(browse, r =>
        {
            Assert.Equal(0, r.Score);
            Assert.False(r.AddSelectedCount);
        });

        List<Result> search = RunQuery("Display adapters/rtx");
        Result rtx = Assert.Single(search);
        Assert.Equal("NVIDIA GeForce RTX 4090", rtx.Title);
        Assert.True(rtx.Score > 0);
        Assert.True(rtx.AddSelectedCount);

        List<Result> recursiveInCategory = RunQuery("Display adapters/>rtx");
        Result rtxRecursive = Assert.Single(recursiveInCategory);
        Assert.Equal("NVIDIA GeForce RTX 4090", rtxRecursive.Title);

        Assert.Empty(RunQuery("Display adapters/>"));
    }

    [Fact]
    public void ExecuteQuery_CategoryNameWithSlash_ResolvesAndMatches()
    {
        List<Result> categorySearch = RunQuery("ATAPI");
        Result cat = Assert.Single(categorySearch);
        Assert.Equal("IDE ATA/ATAPI controllers", cat.Title);

        List<Result> deviceSearch = RunQuery("IDE ATA/ATAPI controllers/intel");
        Result dev = Assert.Single(deviceSearch);
        Assert.Equal("Intel Serial ATA Controller", dev.Title);
    }

    [Fact]
    public void ExecuteQuery_GlobalQuery_SearchesAllDevicesWithoutCategories()
    {
        List<Result> nvidia = RunQuery("nvidia", actionKeyword: "");
        Result dev = Assert.Single(nvidia);
        Assert.Equal("NVIDIA GeForce RTX 4090", dev.Title);
        Assert.True(dev.AddSelectedCount);

        // Category names are excluded on global queries
        Assert.Empty(RunQuery("display", actionKeyword: ""));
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

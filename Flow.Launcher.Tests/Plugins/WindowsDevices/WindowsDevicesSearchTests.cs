using Flow.Launcher.Core.Text;
using Flow.Launcher.Interop.Hardware;
using Flow.Launcher.Plugin.WindowsDevices;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Tests.Plugins.WindowsDevices;

public class WindowsDevicesSearchTests
{
    private readonly StringMatcher _matcher = new(SearchPrecision.Regular);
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
            CreateDevice("PCI\\NVIDIA_4090", "NVIDIA GeForce RTX 4090", displayClass, manufacturer: "NVIDIA Corporation", hardwareIds: [@"PCI\VEN_10DE&DEV_2684"]),
            CreateDevice("PCI\\INTEL_UHD", "Intel UHD Graphics", displayClass, manufacturer: "Intel Corporation", hardwareIds: [@"PCI\VEN_8086&DEV_9A60"]),
            CreateDevice("HDAUDIO\\REALTEK", "Realtek High Definition Audio", soundClass, manufacturer: "Realtek Semiconductor"),
            CreateDevice("PCI\\INTEL_SATA", "Intel Serial ATA Controller", ideClass),
        ];

        List<Main.DeviceEntry> entries = devices
            .Select(d => new Main.DeviceEntry(d, _plugin.CreateDeviceResult(d)))
            .ToList();

        _snapshot = Main.BuildViewSnapshot(entries);
    }

    private static DeviceInfo CreateDevice(
        string instanceId,
        string name,
        DeviceClassInfo deviceClass,
        string? manufacturer = null,
        IReadOnlyList<string>? hardwareIds = null) =>
        new(
            instanceId,
            name,
            manufacturer: manufacturer,
            locationInfo: null,
            deviceClass,
            DeviceClassInfo.DefaultIconPath,
            isPresent: true,
            status: default,
            problem: default,
            problemText: null,
            hardwareIds: hardwareIds);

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
    public void ExecuteQuery_RootSearch_MatchesCategoriesAndDevices()
    {
        List<Result> nvidiaResults = RunQuery("nvidia");
        Result nvidia = Assert.Single(nvidiaResults);
        Assert.Equal("NVIDIA GeForce RTX 4090", nvidia.Title);
        Assert.True(nvidia.Score > 0);
        Assert.True(nvidia.AddSelectedCount);

        List<Result> audioResults = RunQuery("audio");
        Result audio = Assert.Single(audioResults);
        Assert.Equal("Realtek High Definition Audio", audio.Title);
        Assert.True(audio.Score > 0);
        Assert.True(audio.AddSelectedCount);

        List<Result> displayResults = RunQuery("display");
        Result display = Assert.Single(displayResults);
        Assert.Equal("Display adapters", display.Title);
        Assert.True(display.Score > 0);
        Assert.True(display.AddSelectedCount);
        Assert.IsType<DeviceClassInfo>(display.ContextData);
    }

    [Theory]
    [InlineData(">nvidia")]
    [InlineData(">")]
    [InlineData(">   ")]
    public void ExecuteQuery_GreaterThanHasNoSpecialHandling(string search)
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

        Assert.Empty(RunQuery("Display adapters/>rtx"));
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

    [Fact]
    public void ExecuteQuery_MatchesHardwareIdsInstanceIdAndManufacturer()
    {
        Result byHardwareId = Assert.Single(RunQuery("VEN_10DE"));
        Assert.Equal("NVIDIA GeForce RTX 4090", byHardwareId.Title);
        Assert.True(byHardwareId.AddSelectedCount);

        Result byInstanceId = Assert.Single(RunQuery("INTEL_SATA"));
        Assert.Equal("Intel Serial ATA Controller", byInstanceId.Title);

        Result byManufacturer = Assert.Single(RunQuery("Semiconductor"));
        Assert.Equal("Realtek High Definition Audio", byManufacturer.Title);
    }
}

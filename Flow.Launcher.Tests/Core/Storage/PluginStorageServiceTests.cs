using Flow.Launcher.Core.Storage;
using Flow.Launcher.Tests.TestUtilities;
using MemoryPack;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flow.Launcher.Tests.Core.Storage;

[MemoryPackable]
internal sealed partial class SamplePluginCache
{
    public string[] Items { get; set; } = [];
}

internal sealed class SamplePluginSettings
{
    public string Value { get; set; } = "default";
}

public class PluginStorageServiceTests
{
    [Fact]
    public void LoadAndSaveSettings_PersistsJsonAndTracksSingletonInstance()
    {
        using TempDirectory tempDir = new("PluginStorageSettings");
        string settingsRoot = Path.Combine(tempDir.Path, "Settings");
        string cacheRoot = Path.Combine(tempDir.Path, "Cache");

        PluginStorageService service = new(NullLoggerFactory.Instance, settingsRoot, cacheRoot);

        SamplePluginSettings first = service.LoadSettings<SamplePluginSettings>();
        Assert.Equal("default", first.Value);

        first.Value = "updated";
        service.SaveSettings<SamplePluginSettings>();

        // Reloading through a fresh service reads the persisted JSON
        PluginStorageService reloaded = new(NullLoggerFactory.Instance, settingsRoot, cacheRoot);
        SamplePluginSettings loaded = reloaded.LoadSettings<SamplePluginSettings>();
        Assert.Equal("updated", loaded.Value);
    }

    [Fact]
    public async Task LoadAndSaveCache_PersistsBinaryCacheAndSupportsSaveAll()
    {
        using TempDirectory tempDir = new("PluginStorageCache");
        string settingsRoot = Path.Combine(tempDir.Path, "Settings");
        string cacheRoot = Path.Combine(tempDir.Path, "Cache");
        string pluginCacheDir = Path.Combine(cacheRoot, "test-plugin");

        PluginStorageService service = new(NullLoggerFactory.Instance, settingsRoot, cacheRoot);

        SamplePluginCache cache = await service.LoadCacheAsync<SamplePluginCache>("items", pluginCacheDir);
        Assert.Empty(cache.Items);

        cache.Items = ["alpha", "beta"];
        service.SaveAllCaches();

        PluginStorageService reloaded = new(NullLoggerFactory.Instance, settingsRoot, cacheRoot);
        SamplePluginCache loaded = await reloaded.LoadCacheAsync<SamplePluginCache>("items", pluginCacheDir);
        Assert.Equal(["alpha", "beta"], loaded.Items);
    }

    [Fact]
    public void SaveBeforeLoad_DoesNotThrow()
    {
        using TempDirectory tempDir = new("PluginStorageUnloaded");
        PluginStorageService service = new(NullLoggerFactory.Instance, tempDir.Path, tempDir.Path);

        service.SaveSettings<SamplePluginSettings>();
        service.SaveCache<SamplePluginCache>("missing", tempDir.Path);
    }
}

using PowerLauncher.Core.Storage;
using PowerLauncher.Tests.TestUtilities;
using MemoryPack;
using Microsoft.Extensions.Logging.Abstractions;

namespace PowerLauncher.Tests.Core.Storage;

[MemoryPackable]
public sealed partial class SampleBinaryPayload
{
    public string Name { get; set; } = string.Empty;
    public int[] Numbers { get; set; } = [];
}

public sealed class StorageTests : IDisposable
{
    private readonly TempDirectory _tempDir = new("PowerLauncherStorageTests");

    private sealed class SampleJsonSettings
    {
        public string Name { get; set; } = "default";
        public int Count { get; set; }
    }

    public void Dispose() => _tempDir.Dispose();

    [Fact]
    public void JsonStorage_TrySaveBeforeLoad_ThrowsInvalidOperationException()
    {
        JsonStorage<SampleJsonSettings> storage = new(NullLoggerFactory.Instance, _tempDir.FilePath("settings.json"));
        Assert.Throws<InvalidOperationException>(() => storage.TrySave());
    }

    [Fact]
    public void JsonStorage_RoundTripAndBackupFallback_WorkCorrectly()
    {
        string path = _tempDir.FilePath("settings.json");

        JsonStorage<SampleJsonSettings> writer = new(NullLoggerFactory.Instance, path);
        SampleJsonSettings data = writer.TryLoad();
        Assert.Equal("default", data.Name);
        Assert.Same(data, writer.TryLoad());

        data.Name = "v1";
        data.Count = 42;
        Assert.True(writer.TrySave());

        // Second save creates .bak with v1
        data.Name = "v2";
        data.Count = 99;
        Assert.True(writer.TrySave());
        Assert.True(File.Exists(path + ".bak"));

        // Fresh load reads v2
        JsonStorage<SampleJsonSettings> reader = new(NullLoggerFactory.Instance, path);
        SampleJsonSettings loaded = reader.TryLoad();
        Assert.Equal("v2", loaded.Name);
        Assert.Equal(99, loaded.Count);

        // Corrupt primary -> falls back to .bak (v1)
        File.WriteAllText(path, "{ broken json");
        JsonStorage<SampleJsonSettings> recoveryReader = new(NullLoggerFactory.Instance, path);
        SampleJsonSettings recovered = recoveryReader.TryLoad();
        Assert.Equal("v1", recovered.Name);
        Assert.Equal(42, recovered.Count);
    }

    [Fact]
    public void JsonStorage_WhenPrimaryAndBackupCorrupt_CreatesRecoveryBackupAndReturnsNewInstance()
    {
        string path = _tempDir.FilePath("corrupt.json");
        File.WriteAllText(path, "not valid json");
        File.WriteAllText(path + ".bak", "also broken");

        JsonStorage<SampleJsonSettings> storage = new(NullLoggerFactory.Instance, path);
        SampleJsonSettings data = storage.TryLoad();

        Assert.Equal("default", data.Name);
        string[] backups = Directory.GetFiles(_tempDir.Path, "corrupt-backup-*.json");
        Assert.Single(backups);
    }

    [Fact]
    public async Task BinaryStorage_LargePayload_RoundTripsSyncAndAsync()
    {
        string path = _tempDir.FilePath("large.cache");
        int[] largeArray = [.. Enumerable.Range(0, 5000)]; // > 4096 bytes to exercise PooledBufferWriter growth

        BinaryStorage<SampleBinaryPayload> writer = new(NullLoggerFactory.Instance, path);
        SampleBinaryPayload payload = await writer.TryLoadAsync();
        payload.Name = "big";
        payload.Numbers = largeArray;
        Assert.True(writer.TrySave());

        BinaryStorage<SampleBinaryPayload> syncReader = new(NullLoggerFactory.Instance, path);
        SampleBinaryPayload syncLoaded = syncReader.TryLoad();
        Assert.Equal("big", syncLoaded.Name);
        Assert.Equal(largeArray, syncLoaded.Numbers);

        BinaryStorage<SampleBinaryPayload> asyncReader = new(NullLoggerFactory.Instance, path);
        SampleBinaryPayload asyncLoaded = await asyncReader.TryLoadAsync();
        Assert.Equal("big", asyncLoaded.Name);
        Assert.Equal(largeArray, asyncLoaded.Numbers);
    }
}

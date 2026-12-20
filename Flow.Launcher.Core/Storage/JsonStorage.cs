using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Flow.Launcher.Core.Storage;

internal static class JsonStorageDefaults
{
    internal static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
}

/// <summary>
/// Serialize and deserialize an object to and from a JSON file.
/// </summary>
public class JsonStorage<T>(ILoggerFactory loggerFactory, string filePath)
    : Storage<T>(loggerFactory, filePath, true) where T : class, new()
{
    protected override T? Deserialize(Stream stream)
        => JsonSerializer.Deserialize<T>(stream, JsonStorageDefaults.SerializerOptions);

    protected override ValueTask<T?> DeserializeAsync(Stream stream)
        => JsonSerializer.DeserializeAsync<T>(stream, JsonStorageDefaults.SerializerOptions);

    protected override void Serialize(Stream stream, T data)
        => JsonSerializer.Serialize(stream, data, JsonStorageDefaults.SerializerOptions);
}

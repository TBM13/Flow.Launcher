namespace PowerLauncher.Tests.TestUtilities;

internal sealed class TempDirectory : IDisposable
{
    public string Path { get; }

    public TempDirectory(string prefix = "PowerLauncherTest")
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
    }

    public string FilePath(string relativePath) => System.IO.Path.Combine(Path, relativePath);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
        catch
        {
        }
    }
}

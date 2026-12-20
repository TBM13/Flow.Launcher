using System.Windows.Media;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Tests.TestUtilities;

internal sealed class FakeImageLoader : IImageLoader
{
    public static ImageSource CreateFrozenImage()
    {
        DrawingImage img = new();
        img.Freeze();
        return img;
    }

    public ImageSource GenericImageIcon { get; } = CreateFrozenImage();
    public ImageSource GenericProgramIcon { get; } = CreateFrozenImage();
    public ImageSource LoadingIcon { get; } = CreateFrozenImage();

    public Func<string, bool, ValueTask<ImageSource>>? LoadHandler { get; set; }
    public List<(string Path, bool LoadFullImage)> LoadRequests { get; } = [];

    public ValueTask<ImageSource> LoadAsync(string path, bool loadFullImage = false)
    {
        LoadRequests.Add((path, loadFullImage));
        if (LoadHandler is not null)
            return LoadHandler(path, loadFullImage);

        return ValueTask.FromResult(GenericProgramIcon);
    }
}

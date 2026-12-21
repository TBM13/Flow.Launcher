using Flow.Launcher.Core.Image;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.Tests.TestUtilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flow.Launcher.Tests.Core.Image;

public class ImageLoaderTests
{
    [Fact]
    public async Task GetIconIndexAsync_UserProfileDiffersFromNormalFolder()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string normalFolder = Path.Combine(Path.GetTempPath(), $"FlowLauncherTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(normalFolder);

        try
        {
            var profileIcon = await ShellImageHelper.GetIconIndexAsync(userProfile);
            var profileWithTrailingSlashIcon = await ShellImageHelper.GetIconIndexAsync(userProfile + Path.DirectorySeparatorChar);
            var normalFolderIcon = await ShellImageHelper.GetIconIndexAsync(normalFolder);

            Assert.NotNull(profileIcon);
            Assert.NotNull(profileWithTrailingSlashIcon);
            Assert.NotNull(normalFolderIcon);
            Assert.Equal(profileIcon.Value.iconIndex, profileWithTrailingSlashIcon.Value.iconIndex);
            Assert.NotEqual(profileIcon.Value.iconIndex, normalFolderIcon.Value.iconIndex);
        }
        finally
        {
            Directory.Delete(normalFolder);
        }
    }

    [Fact]
    public async Task GetIconIndexAsync_NonExistentPath_ReturnsNull()
    {
        string missingPath = Path.Combine(Path.GetTempPath(), $"FlowLauncherMissing_{Guid.NewGuid():N}");
        var icon = await ShellImageHelper.GetIconIndexAsync(missingPath);
        Assert.Null(icon);
    }

    [Fact]
    public async Task LoadAsync_UserProfileFirst_DoesNotPoisonNormalFolderIconCache()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string normalFolder1 = Path.Combine(Path.GetTempPath(), $"FlowLauncherTest1_{Guid.NewGuid():N}");
        string normalFolder2 = Path.Combine(Path.GetTempPath(), $"FlowLauncherTest2_{Guid.NewGuid():N}");
        Directory.CreateDirectory(normalFolder1);
        Directory.CreateDirectory(normalFolder2);

        try
        {
            ImageLoader loader = new(
                new Logger<ImageLoader>(NullLoggerFactory.Instance),
                FakeImageLoader.CreateFrozenImage(),
                FakeImageLoader.CreateFrozenImage(),
                FakeImageLoader.CreateFrozenImage());

            var userProfileImage = await loader.LoadAsync(userProfile + Path.DirectorySeparatorChar);
            var normalFolderImage1 = await loader.LoadAsync(normalFolder1);
            var normalFolderImage2 = await loader.LoadAsync(normalFolder2);

            Assert.NotSame(userProfileImage, normalFolderImage1);
            Assert.Same(normalFolderImage1, normalFolderImage2);
        }
        finally
        {
            Directory.Delete(normalFolder1);
            Directory.Delete(normalFolder2);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("C:\\invalid\0path")]
    public async Task LoadAsync_InvalidOrEmptyPath_ReturnsGenericIconWithoutThrowing(string invalidPath)
    {
        ImageLoader loader = new(
                new Logger<ImageLoader>(NullLoggerFactory.Instance),
                FakeImageLoader.CreateFrozenImage(),
                FakeImageLoader.CreateFrozenImage(),
                FakeImageLoader.CreateFrozenImage());
        var image = await loader.LoadAsync(invalidPath);
        Assert.Same(loader.GenericProgramIcon, image);
    }
}

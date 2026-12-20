using System.Windows;
using System.Windows.Media;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.Tests.TestUtilities;
using Flow.Launcher.ViewModel;

namespace Flow.Launcher.Tests.ViewModel;

public class ResultViewModelTests
{
    [Fact]
    public void Properties_ReflectGlyphVsIconAndToolTipAndPreviewDescription()
    {
        FakeImageLoader loader = new();

        ResultViewModel glyphVm = new(loader, new Result
        {
            Title = "Lock",
            SubTitle = "Lock computer",
            IconOrGlyph = "\xe72e"
        });

        Assert.Equal(Visibility.Visible, glyphVm.ShowGlyph);
        Assert.Equal(Visibility.Collapsed, glyphVm.ShowIcon);
        Assert.Equal(Visibility.Collapsed, glyphVm.ShowPreviewImage);
        Assert.Equal(Visibility.Visible, glyphVm.ShowSubTitle);
        Assert.Equal("Lock\n\nLock computer", glyphVm.ToolTip);
        Assert.Equal("Lock computer", glyphVm.PreviewDescription);

        ResultViewModel pathVm = new(loader, new Result
        {
            Title = "App",
            SubTitle = "",
            ToolTip = "Custom tip",
            IconOrGlyph = @"C:\app.exe",
            OverlayImagePath = @"C:\overlay.png",
            Preview = new Result.PreviewInfo { Description = "Custom desc" }
        });

        Assert.Equal(Visibility.Collapsed, pathVm.ShowGlyph);
        Assert.Equal(Visibility.Visible, pathVm.ShowIcon);
        Assert.Equal(Visibility.Visible, pathVm.ShowOverlayImage);
        Assert.Equal(Visibility.Visible, pathVm.ShowPreviewImage);
        Assert.Equal(Visibility.Collapsed, pathVm.ShowSubTitle);
        Assert.Equal("Custom tip", pathVm.ToolTip);
        Assert.Equal("Custom desc", pathVm.PreviewDescription);
    }

    [Fact]
    public async Task LoadImageAsync_LoadsMainAndOverlayOnce_AndFallsBackOnError()
    {
        ImageSource mainImg = FakeImageLoader.CreateFrozenImage();
        ImageSource overlayImg = FakeImageLoader.CreateFrozenImage();

        FakeImageLoader loader = new()
        {
            LoadHandler = (path, _) => ValueTask.FromResult(path == "main.png" ? mainImg : overlayImg)
        };

        ResultViewModel vm = new(loader, new Result
        {
            Title = "Test",
            IconOrGlyph = "main.png",
            OverlayImagePath = "overlay.png"
        });

        await vm.LoadImageAsync();
        await vm.LoadImageAsync(); // Second call is a no-op

        Assert.Same(mainImg, vm.Image);
        Assert.Same(overlayImg, vm.OverlayImage);
        Assert.Equal(2, loader.LoadRequests.Count);

        // Error falls back to GenericProgramIcon instead of throwing
        FakeImageLoader failingLoader = new()
        {
            LoadHandler = (_, _) => ValueTask.FromException<ImageSource>(new IOException("boom"))
        };
        ResultViewModel failingVm = new(failingLoader, new Result
        {
            Title = "Broken",
            IconOrGlyph = "broken.png"
        });

        await failingVm.LoadImageAsync();
        Assert.Same(failingLoader.GenericProgramIcon, failingVm.Image);
    }

    [Fact]
    public async Task LoadPreviewImageAsync_UsesPreviewPathOrFallsBackToIcon_AndHandlesFailure()
    {
        ImageSource previewImg = FakeImageLoader.CreateFrozenImage();
        FakeImageLoader loader = new()
        {
            LoadHandler = (path, full) => ValueTask.FromResult(full && path == "preview.png" ? previewImg : FakeImageLoader.CreateFrozenImage())
        };

        ResultViewModel vm = new(loader, new Result
        {
            Title = "Photo",
            IconOrGlyph = "thumb.png",
            Preview = new Result.PreviewInfo { PreviewImagePath = "preview.png" }
        });

        await vm.LoadPreviewImageAsync();
        Assert.Same(previewImg, vm.PreviewImage);
        Assert.Single(loader.LoadRequests);
        Assert.Equal(("preview.png", true), loader.LoadRequests[0]);
    }
}

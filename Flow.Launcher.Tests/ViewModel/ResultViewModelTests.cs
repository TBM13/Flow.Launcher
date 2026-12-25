using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
            OverlayImageOrGlyph = @"C:\overlay.png",
            Preview = new Result.PreviewInfo { Description = "Custom desc" }
        });

        Assert.Equal(Visibility.Collapsed, pathVm.ShowGlyph);
        Assert.Equal(Visibility.Visible, pathVm.ShowIcon);
        Assert.Equal(Visibility.Visible, pathVm.ShowIconArea);
        Assert.Equal(Visibility.Visible, pathVm.ShowOverlayImage);
        Assert.Equal(Visibility.Collapsed, pathVm.ShowOverlayGlyph);
        Assert.Equal(Visibility.Visible, pathVm.ShowPreviewImage);
        Assert.Equal(Visibility.Collapsed, pathVm.ShowSubTitle);
        Assert.Equal("Custom tip", pathVm.ToolTip);
        Assert.Equal("Custom desc", pathVm.PreviewDescription);

        // Glyph overlay on top of a glyph result does not load an overlay image
        ResultViewModel glyphOverlayVm = new(loader, new Result
        {
            Title = "Pinned text",
            IconOrGlyph = "\uE8C8",
            OverlayImageOrGlyph = "\uE718"
        });

        Assert.Equal(Visibility.Visible, glyphOverlayVm.ShowGlyph);
        Assert.Equal(Visibility.Collapsed, glyphOverlayVm.ShowIcon);
        Assert.Equal(Visibility.Visible, glyphOverlayVm.ShowIconArea);
        Assert.Equal(Visibility.Collapsed, glyphOverlayVm.ShowOverlayImage);
        Assert.Equal(Visibility.Visible, glyphOverlayVm.ShowOverlayGlyph);

        // Empty subtitle omits trailing blank lines in default ToolTip
        ResultViewModel titleOnlyVm = new(loader, new Result { Title = "Calculator" });
        Assert.Equal(Visibility.Collapsed, titleOnlyVm.ShowIconArea);
        Assert.Equal("Calculator", titleOnlyVm.ToolTip);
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
            OverlayImageOrGlyph = "overlay.png"
        });

        await vm.LoadImageAsync();
        await vm.LoadImageAsync(); // Second call is a no-op

        Assert.Same(mainImg, vm.Image);
        Assert.Same(overlayImg, vm.OverlayImage);
        Assert.Equal(2, loader.LoadRequests.Count);

        // Error fallback to generic program icon instead of throwing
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
        Assert.Same(Icons.App, failingVm.Image);

        // If main icon succeeds asynchronously while overlay throws, main icon is preserved
        FakeImageLoader partialFailLoader = new()
        {
            LoadHandler = (path, _) => path == "main.png"
                ? new ValueTask<ImageSource>(Task.Run(() => mainImg))
                : new ValueTask<ImageSource>(Task.FromException<ImageSource>(new IOException("overlay failed")))
        };
        ResultViewModel partialVm = new(partialFailLoader, new Result
        {
            Title = "Partial",
            IconOrGlyph = "main.png",
            OverlayImageOrGlyph = "bad-overlay.png"
        });

        await partialVm.LoadImageAsync();
        Assert.Same(mainImg, partialVm.Image);
        Assert.Null(partialVm.OverlayImage);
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

    [Fact]
    public async Task StretchDirection_IsBothForDrawingImageAndDownOnlyForBitmap()
    {
        BitmapSource bitmap = BitmapSource.Create(
            1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 0, 255 }, 4);
        bitmap.Freeze();

        DrawingImage vector = new();
        vector.Freeze();

        FakeImageLoader loader = new()
        {
            LoadHandler = (path, _) => ValueTask.FromResult<ImageSource>(path == "vector" ? vector : bitmap)
        };

        ResultViewModel vm = new(loader, new Result
        {
            Title = "Item",
            IconOrGlyph = "item.png"
        });

        // Initial LoadingIcon is a DrawingImage
        Assert.Equal(StretchDirection.Both, vm.ImageStretchDirection);
        Assert.Equal(StretchDirection.Both, vm.PreviewImageStretchDirection);

        // After loading a BitmapSource, StretchDirection switches to DownOnly
        await vm.LoadImageAsync();
        Assert.Equal(StretchDirection.DownOnly, vm.ImageStretchDirection);
        Assert.Equal(StretchDirection.Both, vm.PreviewImageStretchDirection);

        await vm.LoadPreviewImageAsync();
        Assert.Equal(StretchDirection.DownOnly, vm.PreviewImageStretchDirection);
    }
}

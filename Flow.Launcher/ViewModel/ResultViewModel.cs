using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Launcher.Core.Text;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.ViewModel;

public partial class ResultViewModel : ObservableObject
{
    private readonly IImageLoader _imageLoader;
    private readonly bool _isGlyph;
    private readonly bool _isOverlayGlyph;
    private int _imageLoadStarted;
    private int _previewImageLoadStarted;

    /// <summary>
    /// Gets the center point of this result's UI element in screen coordinates.
    /// Returns null if the element is not loaded or not connected to a visual tree.
    /// </summary>
    internal Func<Point?>? GetScreenCenterPoint { get; set; }

    public Visibility ShowIcon => Result.Icon is not null
        || (!string.IsNullOrEmpty(Result.IconOrGlyph) && !_isGlyph)
        ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowIconArea => ShowIcon == Visibility.Visible || ShowGlyph == Visibility.Visible
        ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowOverlayImage => !string.IsNullOrEmpty(Result.OverlayImageOrGlyph) && !_isOverlayGlyph
        ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowOverlayGlyph => _isOverlayGlyph
        ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowPreviewImage => !string.IsNullOrEmpty(Result.Preview.PreviewImagePath)
        ? Visibility.Visible : ShowIcon;
    public Visibility ShowGlyph => _isGlyph
        ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowSubTitle => string.IsNullOrEmpty(Result.SubTitle) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ShowHotkey => Result.Hotkey is { Hotkey.IsValid: true } ? Visibility.Visible : Visibility.Collapsed;
    public IReadOnlyList<string> HotkeyDisplayParts =>
        Result.Hotkey is { Hotkey.IsValid: true } info ? info.Hotkey.ToDisplayParts() : [];

    public string ToolTip => !string.IsNullOrEmpty(Result.ToolTip)
        ? Result.ToolTip
        : string.IsNullOrEmpty(Result.SubTitle)
            ? Result.Title
            : $"{Result.Title}\n\n{Result.SubTitle}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ImageStretchDirection))]
    public partial ImageSource Image { get; private set; }
    [ObservableProperty]
    public partial ImageSource? OverlayImage { get; private set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewImageStretchDirection))]
    public partial ImageSource PreviewImage { get; private set; }

    public StretchDirection ImageStretchDirection => Image is DrawingImage ? StretchDirection.Both : StretchDirection.DownOnly;
    public StretchDirection PreviewImageStretchDirection => PreviewImage is DrawingImage ? StretchDirection.Both : StretchDirection.DownOnly;

    public string PreviewDescription => Result.Preview.Description ?? Result.SubTitle;

    public Result Result { get; }

    /// <summary>
    /// Final calculated score for sorting and ranking this result.
    /// </summary>
    public int Score { get; }

    /// <summary>
    /// The ID of the plugin that generated this result, or null if the result is not associated with a plugin.
    /// </summary>
    public string? PluginID { get; }

    public ResultViewModel(IImageLoader imageLoader, Result result, string? pluginId = null, int? score = null)
    {
        _imageLoader = imageLoader;
        Result = result;
        PluginID = pluginId;
        Score = score ?? result.Score;
        _isGlyph = result.Icon is null && GlyphUtils.IsGlyph(result.IconOrGlyph);
        _isOverlayGlyph = GlyphUtils.IsGlyph(result.OverlayImageOrGlyph);

        Image = Result.Icon ?? Icons.LoadingPlaceholder;
        PreviewImage = Result.Icon ?? Icons.LoadingPlaceholder;
    }

    public async Task LoadImageAsync()
    {
        if (Interlocked.Exchange(ref _imageLoadStarted, 1) != 0)
            return;

        bool loadMain = Result.Icon is null && ShowIcon == Visibility.Visible;
        bool loadOverlay = ShowOverlayImage == Visibility.Visible;
        if (!loadMain && !loadOverlay)
            return;

        try
        {
            if (loadMain && loadOverlay)
            {
                ValueTask<ImageSource> mainTask = _imageLoader.LoadAsync(Result.IconOrGlyph!, false);
                ValueTask<ImageSource> overlayTask = _imageLoader.LoadAsync(Result.OverlayImageOrGlyph!, false);

                if (mainTask.IsCompletedSuccessfully && overlayTask.IsCompletedSuccessfully)
                {
                    Image = mainTask.Result;
                    OverlayImage = overlayTask.Result;
                }
                else
                {
                    Task<ImageSource> mainAsTask = mainTask.AsTask();
                    Task<ImageSource> overlayAsTask = overlayTask.AsTask();
                    try
                    {
                        await Task.WhenAll(mainAsTask, overlayAsTask);
                        Image = mainAsTask.Result;
                        OverlayImage = overlayAsTask.Result;
                    }
                    catch
                    {
                        Image = mainAsTask.IsCompletedSuccessfully
                            ? mainAsTask.Result
                            : Icons.App;
                        if (overlayAsTask.IsCompletedSuccessfully)
                            OverlayImage = overlayAsTask.Result;
                    }
                }
            }
            else if (loadMain)
            {
                Image = await _imageLoader.LoadAsync(Result.IconOrGlyph!, false);
            }
            else
            {
                OverlayImage = await _imageLoader.LoadAsync(Result.OverlayImageOrGlyph!, false);
            }
        }
        catch
        {
            if (loadMain && ReferenceEquals(Image, Icons.LoadingPlaceholder))
                Image = Icons.App;
        }
    }

    public async Task LoadPreviewImageAsync()
    {
        if (Interlocked.Exchange(ref _previewImageLoadStarted, 1) != 0)
            return;

        string? imagePath = Result.Preview.PreviewImagePath ?? Result.IconOrGlyph;
        if (string.IsNullOrEmpty(imagePath)
            || (Result.Preview.PreviewImagePath is null && Result.Icon is not null)
            || ShowPreviewImage != Visibility.Visible)
            return;

        try
        {
            PreviewImage = await _imageLoader.LoadAsync(imagePath, true);
        }
        catch
        {
            PreviewImage = Icons.App;
        }
    }

    public override bool Equals(object? obj)
    {
        return ReferenceEquals(this, obj) || (obj is ResultViewModel r && Result.Equals(r.Result));
    }

    public override int GetHashCode()
    {
        return Result.GetHashCode();
    }

    public override string ToString()
    {
        return Result.ToString();
    }
}

using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Launcher.Plugin.ClipboardHistory.Core;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Plugin.ClipboardHistory.UI;

public sealed partial class ClipboardPopupItemViewModel : ObservableObject
{
    private readonly IImageLoader? _imageLoader;
    private int _fileIconLoadStarted;

    public ClipboardEntry Entry { get; }

    public Guid Id => Entry.Id;
    public ClipboardEntryKind Kind => Entry.Kind;
    public bool IsPinned => Entry.IsPinned;
    public bool IsText => Entry.Kind == ClipboardEntryKind.Text;
    public bool IsImage => Entry.Kind == ClipboardEntryKind.Image;
    public bool IsFiles => Entry.Kind == ClipboardEntryKind.Files;

    public string PrimaryText => Entry.Kind == ClipboardEntryKind.Text
        ? Entry.MultiLinePreview
        : Entry.SingleLinePreview;

    public string SecondaryText => Entry.Kind == ClipboardEntryKind.Files && Entry.FilePaths.Count > 1
        ? Entry.MultiLinePreview
        : string.Empty;

    public bool HasSecondaryFilesList => Entry.Kind == ClipboardEntryKind.Files && Entry.FilePaths.Count > 1;

    public BitmapSource? Thumbnail => Entry.Thumbnail;
    public string MetaText { get; }
    public string PinMenuHeader => Entry.IsPinned ? "Unpin" : "Pin";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFileIcon))]
    [NotifyPropertyChangedFor(nameof(ShowFallbackFileGlyph))]
    [NotifyPropertyChangedFor(nameof(FileIconStretchDirection))]
    public partial ImageSource? FileIcon { get; private set; }

    public bool HasFileIcon => FileIcon is not null;
    public bool ShowFallbackFileGlyph => FileIcon is null;
    public StretchDirection FileIconStretchDirection =>
        FileIcon is DrawingImage ? StretchDirection.Both : StretchDirection.DownOnly;

    public ClipboardPopupItemViewModel(
        ClipboardEntry entry,
        DateTimeOffset now,
        IImageLoader? imageLoader = null)
    {
        Entry = entry;
        MetaText = entry.FormatCompactMeta(now);
        _imageLoader = imageLoader;
    }

    public async Task LoadFileIconAsync()
    {
        if (!IsFiles
            || _imageLoader is null
            || Entry.FilePaths.Count == 0
            || Interlocked.Exchange(ref _fileIconLoadStarted, 1) != 0)
        {
            return;
        }

        try
        {
            ImageSource loaded = await _imageLoader.LoadAsync(Entry.FilePaths[0], loadFullImage: false);
            if (!ReferenceEquals(loaded, Icons.App) && !ReferenceEquals(loaded, Icons.AppError))
                FileIcon = loaded;
        }
        catch
        {
            // Keep the fallback file glyph when icon loading fails
        }
    }
}

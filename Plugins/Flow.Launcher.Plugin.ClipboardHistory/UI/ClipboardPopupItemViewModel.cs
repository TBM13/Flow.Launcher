using System.Windows.Media.Imaging;
using Flow.Launcher.Plugin.ClipboardHistory.Core;

namespace Flow.Launcher.Plugin.ClipboardHistory.UI;

public sealed class ClipboardPopupItemViewModel
{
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

    public ClipboardPopupItemViewModel(ClipboardEntry entry, DateTimeOffset now)
    {
        Entry = entry;
        MetaText = entry.FormatCompactMeta(now);
    }
}

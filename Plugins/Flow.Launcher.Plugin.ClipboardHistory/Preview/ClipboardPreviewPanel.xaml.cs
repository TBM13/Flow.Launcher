using System.Windows;
using System.Windows.Controls;
using Flow.Launcher.Plugin.ClipboardHistory.Core;

namespace Flow.Launcher.Plugin.ClipboardHistory.Preview;

public partial class ClipboardPreviewPanel : UserControl
{
    private const int MaxPreviewTextLength = 16_000;

    public ClipboardPreviewPanel(ClipboardEntry entry)
    {
        InitializeComponent();

        MetadataText.Text = entry.FormatCompactMeta(DateTimeOffset.Now);
        PinnedBadge.Visibility = entry.IsPinned ? Visibility.Visible : Visibility.Collapsed;

        switch (entry.Kind)
        {
            case ClipboardEntryKind.Text:
                TextPreviewContainer.Visibility = Visibility.Visible;
                string fullText = entry.Text ?? string.Empty;
                FullTextBlock.Text = fullText.Length > MaxPreviewTextLength
                    ? string.Concat(fullText.AsSpan(0, MaxPreviewTextLength), "\n\n… (truncated in preview)")
                    : fullText;
                break;

            case ClipboardEntryKind.Image:
                ImagePreviewContainer.Visibility = Visibility.Visible;
                FullImageView.Source = entry.DecodeFullImage() ?? entry.Thumbnail;
                break;

            case ClipboardEntryKind.Files:
                FilesPreviewContainer.Visibility = Visibility.Visible;
                FilesListControl.ItemsSource = entry.FilePaths;
                break;
        }
    }
}

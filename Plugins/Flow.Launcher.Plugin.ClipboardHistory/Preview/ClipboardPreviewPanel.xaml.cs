using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Flow.Launcher.Plugin.ClipboardHistory.Core;

namespace Flow.Launcher.Plugin.ClipboardHistory.Preview;

public partial class ClipboardPreviewPanel : UserControl
{
    private const int MaxPreviewTextLength = 16_000;

    private ScrollViewer? _textScrollViewer;

    public ClipboardEntry Entry { get; }
    public bool IsTextPreview => Entry.Kind == ClipboardEntryKind.Text;
    public bool HasTextSelection => IsTextPreview && FullTextBox.SelectionLength > 0;

    public ClipboardPreviewPanel(ClipboardEntry entry, Thickness? contentMargin = null)
    {
        Entry = entry;
        InitializeComponent();

        if (contentMargin.HasValue)
            RootGrid.Margin = contentMargin.Value;

        MetadataText.Text = entry.FormatCompactMeta(DateTimeOffset.Now);
        PinnedBadge.Visibility = entry.IsPinned ? Visibility.Visible : Visibility.Collapsed;

        switch (entry.Kind)
        {
            case ClipboardEntryKind.Text:
                TextPreviewContainer.Visibility = Visibility.Visible;
                string fullText = entry.Text ?? string.Empty;
                FullTextBox.Text = fullText.Length > MaxPreviewTextLength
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

    public void FocusForKeyboardNavigation()
    {
        if (IsTextPreview)
        {
            FullTextBox.Focus();
            Keyboard.Focus(FullTextBox);
            FullTextBox.CaretIndex = 0;
            FullTextBox.SelectionLength = 0;
        }
        else
        {
            Focus();
            Keyboard.Focus(this);
        }
    }

    public bool CopySelectedText()
    {
        if (!HasTextSelection)
            return false;

        FullTextBox.Copy();
        return true;
    }

    public bool ScrollDown()
    {
        if (IsTextPreview)
        {
            if (GetTextScrollViewer() is not { ScrollableHeight: > 0 })
                return false;

            FullTextBox.LineDown();
            SyncCaretIntoVisibleLines(preferTop: true);
            return true;
        }

        if (Entry.Kind == ClipboardEntryKind.Files)
        {
            FilesScrollViewer.LineDown();
            return true;
        }

        return false;
    }

    public bool ScrollUp()
    {
        if (IsTextPreview)
        {
            if (GetTextScrollViewer() is not { ScrollableHeight: > 0 })
                return false;

            FullTextBox.LineUp();
            SyncCaretIntoVisibleLines(preferTop: false);
            return true;
        }

        if (Entry.Kind == ClipboardEntryKind.Files)
        {
            FilesScrollViewer.LineUp();
            return true;
        }

        return false;
    }

    public void ScrollPageDown()
    {
        if (IsTextPreview)
        {
            FullTextBox.PageDown();
            SyncCaretIntoVisibleLines(preferTop: true);
        }
        else if (Entry.Kind == ClipboardEntryKind.Files)
        {
            FilesScrollViewer.PageDown();
        }
    }

    public void ScrollPageUp()
    {
        if (IsTextPreview)
        {
            FullTextBox.PageUp();
            SyncCaretIntoVisibleLines(preferTop: false);
        }
        else if (Entry.Kind == ClipboardEntryKind.Files)
        {
            FilesScrollViewer.PageUp();
        }
    }

    public void ScrollToTop()
    {
        if (IsTextPreview)
        {
            FullTextBox.ScrollToHome();
            if (FullTextBox.SelectionLength == 0)
                FullTextBox.CaretIndex = 0;
        }
        else if (Entry.Kind == ClipboardEntryKind.Files)
        {
            FilesScrollViewer.ScrollToTop();
        }
    }

    public void ScrollToBottom()
    {
        if (IsTextPreview)
        {
            FullTextBox.ScrollToEnd();
            if (FullTextBox.SelectionLength == 0)
                FullTextBox.CaretIndex = FullTextBox.Text.Length;
        }
        else if (Entry.Kind == ClipboardEntryKind.Files)
        {
            FilesScrollViewer.ScrollToBottom();
        }
    }

    private ScrollViewer? GetTextScrollViewer()
    {
        if (_textScrollViewer is null && FullTextBox.Template is not null)
        {
            FullTextBox.ApplyTemplate();
            _textScrollViewer = FullTextBox.Template.FindName("PART_ContentHost", FullTextBox) as ScrollViewer;
        }

        return _textScrollViewer;
    }

    private void SyncCaretIntoVisibleLines(bool preferTop)
    {
        if (FullTextBox.SelectionLength > 0)
            return;

        int firstVisible = FullTextBox.GetFirstVisibleLineIndex();
        int lastVisible = FullTextBox.GetLastVisibleLineIndex();
        if (firstVisible < 0 || lastVisible < firstVisible)
            return;

        int currentLine = FullTextBox.GetLineIndexFromCharacterIndex(FullTextBox.CaretIndex);
        if (currentLine >= firstVisible && currentLine <= lastVisible)
            return;

        int targetLine = preferTop ? firstVisible : lastVisible;
        int charIndex = FullTextBox.GetCharacterIndexFromLineIndex(targetLine);
        if (charIndex >= 0)
            FullTextBox.CaretIndex = charIndex;
    }
}

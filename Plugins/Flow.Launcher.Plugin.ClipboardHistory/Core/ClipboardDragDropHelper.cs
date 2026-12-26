using System.IO;
using System.Text;
using System.Windows;

namespace Flow.Launcher.Plugin.ClipboardHistory.Core;

/// <summary>
/// Materializes temporary files and builds WPF <see cref="DataObject"/> payloads
/// for dragging clipboard history entries to external apps or File Explorer.
/// </summary>
public sealed class ClipboardDragDropHelper
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _tempDirectory;
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, string> _materializedFiles = [];

    public ClipboardDragDropHelper(string? tempDirectory = null)
    {
        _tempDirectory = tempDirectory
            ?? Path.Combine(Path.GetTempPath(), "Flow.Launcher", "ClipboardHistoryDrag");
    }

    /// <summary>
    /// Creates a drag-and-drop <see cref="DataObject"/> for the specified clipboard entry,
    /// writing a temporary <c>.txt</c> file for text entries or <c>.png</c> file for image entries.
    /// </summary>
    public DataObject? CreateDragData(ClipboardEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        switch (entry.Kind)
        {
            case ClipboardEntryKind.Text when !string.IsNullOrEmpty(entry.Text):
                {
                    string filePath = MaterializeFile(entry, ".txt", path => File.WriteAllText(path, entry.Text, Utf8NoBom));
                    DataObject data = new();
                    data.SetData(DataFormats.FileDrop, new[] { filePath });
                    data.SetData(DataFormats.UnicodeText, entry.Text);
                    return data;
                }

            case ClipboardEntryKind.Image when entry.ImagePngBytes is { Length: > 0 }:
                {
                    string filePath = MaterializeFile(entry, ".png", path => File.WriteAllBytes(path, entry.ImagePngBytes));
                    return new DataObject(DataFormats.FileDrop, new[] { filePath });
                }

            case ClipboardEntryKind.Files when entry.FilePaths.Count > 0:
                {
                    string[] existing = [.. entry.FilePaths.Where(Path.Exists)];
                    if (existing.Length == 0)
                        return null;

                    return new DataObject(DataFormats.FileDrop, existing);
                }

            default:
                return null;
        }
    }

    private string MaterializeFile(ClipboardEntry entry, string extension, Action<string> writeFile)
    {
        lock (_lock)
        {
            if (_materializedFiles.TryGetValue(entry.Id, out string? existingPath)
                && File.Exists(existingPath))
            {
                return existingPath;
            }

            Directory.CreateDirectory(_tempDirectory);
            string timestamp = entry.CopiedAt.LocalDateTime.ToString("yyyyMMdd_HHmmss");
            string shortId = entry.Id.ToString("N")[..6];
            string filePath = Path.Combine(_tempDirectory, $"clipboard_{timestamp}_{shortId}{extension}");

            writeFile(filePath);
            _materializedFiles[entry.Id] = filePath;
            return filePath;
        }
    }

    /// <summary>
    /// Deletes temporary files created during this session as well as any stale files
    /// left behind in the dedicated drag temp directory from previous crashed runs (best-effort).
    /// </summary>
    public void CleanupTempFiles()
    {
        lock (_lock)
            _materializedFiles.Clear();

        try
        {
            if (!Directory.Exists(_tempDirectory))
                return;

            foreach (string file in Directory.EnumerateFiles(_tempDirectory))
                TryDeleteFile(file);

            if (!Directory.EnumerateFileSystemEntries(_tempDirectory).Any())
                Directory.Delete(_tempDirectory);
        }
        catch
        {
        }
    }

    /// <summary>
    /// Removes tracked temp files for entries that are no longer in the store so
    /// long-running sessions keep both memory and temp disk usage bounded.
    /// </summary>
    public void PruneRemovedEntries(IReadOnlyCollection<Guid> activeEntryIds)
    {
        List<string>? stalePaths = null;
        lock (_lock)
        {
            if (_materializedFiles.Count == 0)
                return;

            HashSet<Guid> activeSet = activeEntryIds as HashSet<Guid> ?? [.. activeEntryIds];
            List<Guid>? staleIds = null;

            foreach (var (id, path) in _materializedFiles)
            {
                if (!activeSet.Contains(id))
                {
                    (staleIds ??= []).Add(id);
                    (stalePaths ??= []).Add(path);
                }
            }

            if (staleIds is not null)
            {
                foreach (Guid id in staleIds)
                    _materializedFiles.Remove(id);
            }
        }

        if (stalePaths is not null)
        {
            foreach (string path in stalePaths)
                TryDeleteFile(path);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}

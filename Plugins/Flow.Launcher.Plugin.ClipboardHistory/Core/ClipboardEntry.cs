using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Plugin.ClipboardHistory.Core;

public sealed class ClipboardEntry
{
    public Guid Id { get; }
    public ClipboardEntryKind Kind { get; }
    public string ContentKey { get; }
    public DateTimeOffset CopiedAt { get; internal set; }
    public bool IsPinned { get; internal set; }

    // Text payload
    public string? Text { get; }
    public string SingleLinePreview { get; }
    public string MultiLinePreview { get; }
    public int LineCount { get; }
    public int CharacterCount { get; }

    // Image payload (compressed PNG bytes in RAM + small frozen thumbnail for lists)
    public byte[]? ImagePngBytes { get; }
    public int ImageWidth { get; }
    public int ImageHeight { get; }
    public BitmapSource? Thumbnail { get; }

    // Files payload
    public IReadOnlyList<string> FilePaths { get; }
    public string SearchableText { get; }

    private ClipboardEntry(
        Guid id,
        ClipboardEntryKind kind,
        string contentKey,
        DateTimeOffset copiedAt,
        string singleLinePreview,
        string multiLinePreview,
        string searchableText,
        string? text = null,
        int lineCount = 0,
        int characterCount = 0,
        byte[]? imagePngBytes = null,
        int imageWidth = 0,
        int imageHeight = 0,
        BitmapSource? thumbnail = null,
        IReadOnlyList<string>? filePaths = null)
    {
        Id = id;
        Kind = kind;
        ContentKey = contentKey;
        CopiedAt = copiedAt;
        SingleLinePreview = singleLinePreview;
        MultiLinePreview = multiLinePreview;
        SearchableText = searchableText;
        Text = text;
        LineCount = lineCount;
        CharacterCount = characterCount;
        ImagePngBytes = imagePngBytes;
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        Thumbnail = thumbnail;
        FilePaths = filePaths ?? [];
    }

    public static ClipboardEntry CreateText(string text, DateTimeOffset? copiedAt = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        string contentKey = ComputeTextKey(text);
        int lineCount = CountLines(text);
        string singleLine = BuildSingleLinePreview(text, maxLength: 140);
        string multiLine = BuildMultiLinePreview(text, maxLines: 3, maxLength: 260);

        return new ClipboardEntry(
            id: Guid.NewGuid(),
            kind: ClipboardEntryKind.Text,
            contentKey: contentKey,
            copiedAt: copiedAt ?? DateTimeOffset.Now,
            singleLinePreview: singleLine,
            multiLinePreview: multiLine,
            searchableText: text,
            text: text,
            lineCount: lineCount,
            characterCount: text.Length);
    }

    public static ClipboardEntry CreateImage(
        byte[] pngBytes,
        int width,
        int height,
        BitmapSource? thumbnail,
        DateTimeOffset? copiedAt = null)
    {
        ArgumentNullException.ThrowIfNull(pngBytes);

        string hash = Convert.ToHexString(SHA256.HashData(pngBytes));
        string title = $"Image ({width} × {height})";
        string searchable = $"image png picture screenshot {width}x{height} {width} {height}";

        return new ClipboardEntry(
            id: Guid.NewGuid(),
            kind: ClipboardEntryKind.Image,
            contentKey: $"I:{hash}",
            copiedAt: copiedAt ?? DateTimeOffset.Now,
            singleLinePreview: title,
            multiLinePreview: title,
            searchableText: searchable,
            imagePngBytes: pngBytes,
            imageWidth: width,
            imageHeight: height,
            thumbnail: thumbnail);
    }

    public static ClipboardEntry CreateFiles(IReadOnlyList<string> filePaths, DateTimeOffset? copiedAt = null)
    {
        ArgumentNullException.ThrowIfNull(filePaths);

        List<string> normalized = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in filePaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            string trimmed = raw.Trim();
            if (seen.Add(trimmed))
                normalized.Add(trimmed);
        }

        if (normalized.Count == 0)
            throw new ArgumentException("At least one valid file path is required.", nameof(filePaths));

        string keyPayload = string.Join('\0', normalized.Select(static p => p.ToUpperInvariant()));
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyPayload)));

        string firstName = GetPathDisplayName(normalized[0]);
        string title = normalized.Count == 1
            ? firstName
            : $"{firstName} (+{normalized.Count - 1} more)";

        string multiLine = normalized.Count == 1
            ? normalized[0]
            : string.Join(Environment.NewLine, normalized.Take(3).Select(GetPathDisplayName))
                + (normalized.Count > 3 ? $"{Environment.NewLine}+{normalized.Count - 3} more" : string.Empty);

        string searchable = string.Join(' ', normalized.Select(static p => $"{GetPathDisplayName(p)} {p}"));

        return new ClipboardEntry(
            id: Guid.NewGuid(),
            kind: ClipboardEntryKind.Files,
            contentKey: $"F:{hash}",
            copiedAt: copiedAt ?? DateTimeOffset.Now,
            singleLinePreview: title,
            multiLinePreview: multiLine,
            searchableText: $"file folder {searchable}",
            filePaths: normalized);
    }

    public BitmapSource? DecodeFullImage()
    {
        if (Kind != ClipboardEntryKind.Image || ImagePngBytes is not { Length: > 0 })
            return null;

        using MemoryStream stream = new(ImagePngBytes, writable: false);
        BitmapImage bitmap = new();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    public string FormatSubtitle(DateTimeOffset now)
    {
        string relativeTime = FormatRelativeTime(CopiedAt, now);
        string pinPrefix = IsPinned ? "Pinned  •  " : string.Empty;

        return Kind switch
        {
            ClipboardEntryKind.Text => LineCount > 1
                ? $"{pinPrefix}Text  •  {LineCount} lines  •  {CharacterCount:N0} chars  •  {relativeTime}"
                : $"{pinPrefix}Text  •  {CharacterCount:N0} {(CharacterCount == 1 ? "char" : "chars")}  •  {relativeTime}",

            ClipboardEntryKind.Image =>
                $"{pinPrefix}Image  •  {FormatByteSize(ImagePngBytes?.Length ?? 0)}  •  {relativeTime}",

            ClipboardEntryKind.Files => FilePaths.Count == 1
                ? $"{pinPrefix}{(Path.GetDirectoryName(FilePaths[0]) is { Length: > 0 } dir ? dir : FilePaths[0])}  •  {relativeTime}"
                : $"{pinPrefix}{FilePaths.Count} items  •  {Path.GetDirectoryName(FilePaths[0])}  •  {relativeTime}",

            _ => relativeTime
        };
    }

    public string FormatCompactMeta(DateTimeOffset now)
    {
        string relativeTime = FormatRelativeTime(CopiedAt, now);

        return Kind switch
        {
            ClipboardEntryKind.Text => LineCount > 1
                ? $"{LineCount} lines  •  {CharacterCount:N0} chars  •  {relativeTime}"
                : $"{CharacterCount:N0} {(CharacterCount == 1 ? "char" : "chars")}  •  {relativeTime}",

            ClipboardEntryKind.Image =>
                $"{ImageWidth} × {ImageHeight}  •  {FormatByteSize(ImagePngBytes?.Length ?? 0)}  •  {relativeTime}",

            ClipboardEntryKind.Files => FilePaths.Count == 1
                ? $"{(Path.GetDirectoryName(FilePaths[0]) is { Length: > 0 } dir ? dir : "File")}  •  {relativeTime}"
                : $"{FilePaths.Count} files  •  {relativeTime}",

            _ => relativeTime
        };
    }

    public int MatchScore(string query, IStringMatcher? matcher)
    {
        if (string.IsNullOrWhiteSpace(query))
            return 1;

        ReadOnlySpan<char> trimmed = query.AsSpan().Trim();
        int best = 0;

        if (matcher is not null)
        {
            int titleScore = matcher.FuzzySearch(trimmed, SingleLinePreview);
            if (titleScore > best)
                best = titleScore;

            if (Kind == ClipboardEntryKind.Files)
            {
                foreach (string path in FilePaths)
                {
                    int pathScore = matcher.FuzzySearchBest(trimmed, GetPathDisplayName(path), path);
                    if (pathScore > best)
                        best = pathScore;
                }
            }
            else if (Kind == ClipboardEntryKind.Image)
            {
                int metaScore = matcher.FuzzySearch(trimmed, SearchableText);
                if (metaScore > best)
                    best = metaScore;
            }
        }

        // Exact case-insensitive substring fallback (handles long multiline text where fuzzy DP caps out)
        int idx = SearchableText.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            int substringScore = idx == 0 ? 120 : 90;
            if (substringScore > best)
                best = substringScore;
        }
        else if (trimmed.Contains(' '))
        {
            // Multi-word AND substring match across searchable text
            bool allFound = true;
            foreach (Range wordRange in trimmed.Split(' '))
            {
                ReadOnlySpan<char> word = trimmed[wordRange];
                if (word.IsEmpty)
                    continue;

                if (SearchableText.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    allFound = false;
                    break;
                }
            }

            if (allFound && best < 75)
                best = 75;
        }

        return best;
    }

    public static string FormatRelativeTime(DateTimeOffset timestamp, DateTimeOffset now)
    {
        TimeSpan delta = now - timestamp;
        if (delta.TotalSeconds < 10)
            return "Just now";
        if (delta.TotalSeconds < 60)
            return $"{(int)delta.TotalSeconds}s ago";
        if (delta.TotalMinutes < 60)
            return $"{(int)delta.TotalMinutes}m ago";
        if (delta.TotalHours < 24)
            return $"{(int)delta.TotalHours}h ago";
        if (delta.TotalDays < 7)
            return $"{(int)delta.TotalDays}d ago";

        return timestamp.LocalDateTime.ToString("MMM d, HH:mm");
    }

    public static string FormatByteSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024 * 1024)
            return $"{bytes / 1024.0:F1} KB";

        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }

    private static string ComputeTextKey(string text)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return $"T:{Convert.ToHexString(hash)}";
    }

    private static int CountLines(string text)
    {
        if (text.Length == 0)
            return 0;

        int lines = 1;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
                lines++;
        }

        return lines;
    }

    internal static string BuildSingleLinePreview(string text, int maxLength)
    {
        StringBuilder sb = new(Math.Min(text.Length, maxLength + 1));
        bool lastWasSpace = true;

        for (int i = 0; i < text.Length && sb.Length < maxLength; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c))
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
            }
            else if (!char.IsControl(c))
            {
                sb.Append(c);
                lastWasSpace = false;
            }
        }

        string result = sb.ToString().TrimEnd();
        if (result.Length == maxLength && text.Trim().Length > maxLength)
            return string.Concat(result.AsSpan(0, maxLength - 1), "…");

        return result.Length > 0 ? result : "(Whitespace)";
    }

    internal static string BuildMultiLinePreview(string text, int maxLines, int maxLength)
    {
        StringBuilder sb = new(Math.Min(text.Length, maxLength + 1));
        int lines = 1;
        bool truncated = false;

        ReadOnlySpan<char> span = text.AsSpan().Trim();
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (c == '\r')
            {
                if (i + 1 < span.Length && span[i + 1] == '\n')
                    i++;

                if (lines >= maxLines)
                {
                    truncated = true;
                    break;
                }

                sb.Append('\n');
                lines++;
                continue;
            }

            if (c == '\n')
            {
                if (lines >= maxLines)
                {
                    truncated = true;
                    break;
                }

                sb.Append('\n');
                lines++;
                continue;
            }

            if (c == '\t')
                c = ' ';
            else if (char.IsControl(c))
                continue;

            if (sb.Length >= maxLength)
            {
                truncated = true;
                break;
            }

            sb.Append(c);
        }

        string result = sb.ToString().TrimEnd();
        if (truncated && result.Length > 0)
            return $"{result}…";

        return result.Length > 0 ? result : "(Whitespace)";
    }

    private static string GetPathDisplayName(string path)
    {
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? path : name;
    }
}

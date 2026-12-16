using Windows.Win32;
using Windows.Win32.Storage.FileSystem;

namespace Flow.Launcher.Interop.Files;

/// <summary>
/// Wrapper of <see cref="FILE_FLAGS_AND_ATTRIBUTES"/>.
/// </summary>
public enum FileAttribs
{
    ReadOnly = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_READONLY,
    Hidden = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_HIDDEN,
    System = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_SYSTEM,
    Directory = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_DIRECTORY,
    Archive = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_ARCHIVE,
    Device = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_DEVICE,
    Normal = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL,
    Temporary = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_TEMPORARY,
    SparseFile = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_SPARSE_FILE,
    ReparsePoint = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_REPARSE_POINT,
    Compressed = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_COMPRESSED,
    Offline = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_OFFLINE,
    NotContentIndexed = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NOT_CONTENT_INDEXED,
    Encrypted = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_ENCRYPTED,
    IntegrityStream = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_INTEGRITY_STREAM,
    Virtual = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_VIRTUAL,
    NoScrubData = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NO_SCRUB_DATA,
    Pinned = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_PINNED,
    Unpinned = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_UNPINNED,
    RecallOnOpen = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_RECALL_ON_OPEN,
    RecallOnDataAccess = (int)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS
}

public static class FileHelper
{
    /// <summary>
    /// Checks whether the given extension is a known media extension.
    /// </summary>
    /// <param name="ext">The file extension with the leading dot.</param>
    public static bool IsMediaExtension(ReadOnlySpan<char> ext) => ext switch
    {
        // Images
        ['.', 'p' or 'P', 'n' or 'N', 'g' or 'G'] => true, // png
        ['.', 'j' or 'J', 'p' or 'P', 'g' or 'G'] => true, // jpg
        ['.', 'j' or 'J', 'p' or 'P', 'e' or 'E', 'g' or 'G'] => true, // jpeg
        ['.', 'i' or 'I', 'c' or 'C', 'o' or 'O'] => true, // ico
        ['.', 'g' or 'G', 'i' or 'I', 'f' or 'F'] => true, // gif
        ['.', 'b' or 'B', 'm' or 'M', 'p' or 'P'] => true, // bmp
        ['.', 't' or 'T', 'i' or 'I', 'f' or 'F', 'f' or 'F'] => true, // tiff
        ['.', 'w' or 'W', 'e' or 'E', 'b' or 'B', 'p' or 'P'] => true, // webp

        // Video/audio
        ['.', 'm' or 'M', 'p' or 'P', '3'] => true, // mp3
        ['.', 'm' or 'M', 'p' or 'P', '4'] => true, // mp4
        ['.', 'm' or 'M', 'k' or 'K', 'v' or 'V'] => true, // mkv
        ['.', 'w' or 'W', 'e' or 'E', 'b' or 'B', 'm' or 'M'] => true, // webm
        _ => false,
    };

    /// <summary>
    /// Attempts to get the attributes of the file or directory at the given path.
    /// </summary>
    /// <remarks>
    /// Use this when you need to know both the file/dir's attributes and whether it exists on a hot-path.
    /// </remarks>
    /// <param name="path">The path to the file or directory.</param>
    /// <returns>True if the attributes are successfully retrieved (which means the path is valid).</returns>
    public static bool TryGetAttributes(string path, out FileAttribs attributes)
    {
        uint attrFlags = PInvoke.GetFileAttributes(path);
        if (attrFlags == PInvoke.INVALID_FILE_ATTRIBUTES)
        {
            // Path does not exist or something went wrong

            attributes = default;
            return false;
        }

        attributes = (FileAttribs)attrFlags;
        return true;
    }
}

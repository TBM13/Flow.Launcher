using System.IO;
using Windows.Win32;

namespace Flow.Launcher.Interop.Files;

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
    /// Checks whether the given extension supports running as administrator via the shell <c>runas</c> verb.
    /// </summary>
    /// <param name="ext">The file extension with the leading dot.</param>
    public static bool CanRunAsAdministrator(ReadOnlySpan<char> ext) => ext switch
    {
        ['.', 'e' or 'E', 'x' or 'X', 'e' or 'E'] => true, // exe
        ['.', 'b' or 'B', 'a' or 'A', 't' or 'T'] => true, // bat
        ['.', 'c' or 'C', 'm' or 'M', 'd' or 'D'] => true, // cmd
        ['.', 'm' or 'M', 's' or 'S', 'c' or 'C'] => true, // msc
        ['.', 'c' or 'C', 'p' or 'P', 'l' or 'L'] => true, // cpl
        ['.', 'l' or 'L', 'n' or 'N', 'k' or 'K'] => true, // lnk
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
    public static bool TryGetAttributes(string path, out FileAttributes attributes)
    {
        uint attrFlags = PInvoke.GetFileAttributes(path);
        if (attrFlags == PInvoke.INVALID_FILE_ATTRIBUTES)
        {
            attributes = default;
            return false;
        }

        attributes = (FileAttributes)attrFlags;
        return true;
    }
}

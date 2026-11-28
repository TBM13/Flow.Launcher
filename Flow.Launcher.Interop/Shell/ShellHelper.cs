using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace Flow.Launcher.Interop.Shell;

public static class ShellHelper
{
    private static readonly HRESULT E_INSUFFICIENT_BUFFER =
        PInvoke.HRESULT_FROM_WIN32(WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER);

    /// <summary>
    /// Extracts a localized string from an indirect string reference (e.g. "@shell32.dll,-4117").
    /// </summary>
    /// <exception cref="ArgumentException"></exception>
    [SkipLocalsInit]
    public static string? LoadIndirectString(string indirectString)
    {
        if (!indirectString.StartsWith('@'))
            throw new ArgumentException(
                "The string is not a valid indirect string reference", nameof(indirectString));

        static string SliceToNull(ReadOnlySpan<char> buffer)
        {
            int nullIndex = buffer.IndexOf('\0');
            return (nullIndex >= 0 ? buffer[..nullIndex] : buffer).ToString();
        }

        // Fast path: Attempt with a small buffer first
        Span<char> stackBuffer = stackalloc char[512];
        HRESULT hr = PInvoke.SHLoadIndirectString(indirectString, stackBuffer);
        if (hr.Succeeded)
            return SliceToNull(stackBuffer);

        // SHLoadIndirectString may return E_FAIL or ERROR_INSUFFICIENT_BUFFER
        // when the buffer is too small. Retry once with a pooled buffer.
        if (hr == HRESULT.E_FAIL || hr == E_INSUFFICIENT_BUFFER)
        {
            char[] rented = ArrayPool<char>.Shared.Rent(8192);
            try
            {
                hr = PInvoke.SHLoadIndirectString(indirectString, rented);
                if (hr.Succeeded)
                    return SliceToNull(rented);
            }
            finally
            {
                ArrayPool<char>.Shared.Return(rented);
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the friendly, localized display name of a shell item (e.g. "File Explorer" for explorer.exe).
    /// </summary>
    /// <exception cref="COMException"/>
    public static unsafe string GetDisplayName(string path)
    {
        // Object handled by GC
        PInvoke.SHCreateItemFromParsingName(
            path, null, out IShellItem shellItem).ThrowOnFailure();

        PWSTR displayName = default;
        try
        {
            shellItem.GetDisplayName(SIGDN.SIGDN_NORMALDISPLAY, out displayName)
                .ThrowOnFailure();
            return displayName.ToString();
        }
        finally
        {
            if (displayName.Value is not null)
                PInvoke.CoTaskMemFree(displayName);
        }
    }
}

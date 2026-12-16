using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Flow.Launcher.Interop.Shell;

/// <summary>
/// Subenum of <see cref="SIIGBF"/>.
/// </summary>
[Flags]
public enum ShellItemImageFlags
{
    /// <summary>
    /// Default behavior:
    /// <list type="bullet">
    /// <item>Try to get a thumbnail first, fallback to icon if it is not available.</item>
    /// <item>Shrink the bitmap when it is larger than the requested size.</item>
    /// </list>
    /// </summary>
    Default = SIIGBF.SIIGBF_RESIZETOFIT,

    /// <summary>
    /// Do not shrink the bitmap when it is larger than the requested size.
    /// </summary>
    BiggerSizeOk = SIIGBF.SIIGBF_BIGGERSIZEOK,
    /// <summary>
    /// If necessary, stretch the bitmap so that the height and width fit the given size.
    /// </summary>
    ScaleUp = SIIGBF.SIIGBF_SCALEUP,

    /// <summary>
    /// Return only the icon, never the thumbnail.
    /// </summary>
    IconOnly = SIIGBF.SIIGBF_ICONONLY,
    /// <summary>
    /// Return only the thumbnail, never the icon.
    /// </summary>
    /// <remarks>Not all items have thumbnails. The operation will fail in those cases.</remarks>
    ThumbnailOnly = SIIGBF.SIIGBF_THUMBNAILONLY,

    /// <summary>
    /// Get the item's icon only if it is cached in memory.
    /// <para/>
    /// If it is not, fallback to a per-class icon.
    /// </summary>
    /// <remarks>Does not access the disk.</remarks>
    InMemoryOnly = SIIGBF.SIIGBF_MEMORYONLY,

    /// <summary>
    /// Allows access to the disk, but only to retrieve a cached item.
    /// <para/>
    /// If the thumbnail has never been generated before, skips generation
    /// and instead returns a cached per-instance icon or fails.
    /// </summary>
    /// <remarks>Does not extract a thumbnail or icon, which can be expensive.</remarks>
    InCacheOnly = SIIGBF.SIIGBF_INCACHEONLY,
}

public static class ShellImageHelper
{
    /// <summary>
    /// Obtains the icon or thumbnail for the specified file.
    /// </summary>
    /// <param name="fullPath">The absolute path to the file.</param>
    /// <param name="width">Width in physical device pixels.</param>
    /// <param name="height">Height in physical device pixels.</param>
    public static Task<BitmapSource> GetThumbnailOrIconAsync(
        string fullPath, int width, int height, ShellItemImageFlags options)
    {
        return STADispatcher.InvokeAsync(() =>
        {
            HBITMAP hBitmap = GetHBitmap(fullPath, width, height, options);
            try
            {
                BitmapSource bitmap = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                PInvoke.DeleteObject(hBitmap);
            }
        });
    }

    /// <returns>An HBITMAP handle containing the image. Caller must free the handle when finished.</returns>
    /// <exception cref="COMException"></exception>
    /// <exception cref="InvalidOperationException"></exception>
    private static unsafe HBITMAP GetHBitmap(string path, int width, int height, ShellItemImageFlags options)
    {
        // Object managed by GC
        PInvoke.SHCreateItemFromParsingName(
            path, null, out IShellItemImageFactory imageFactory).ThrowOnFailure();

        SIZE size = new SIZE
        {
            cx = width,
            cy = height
        };

        HBITMAP hBitmap = default;
        imageFactory.GetImage(size, (SIIGBF)options, &hBitmap).ThrowOnFailure();
        return hBitmap;
    }

    /// <summary>
    /// Tries to get the icon index and overlay index of a file/directory.
    /// </summary>
    /// <returns>Null if the indexes could not be retrieved.</returns>
    public static unsafe Task<(int iconIndex, int overlayIndex)?> GetIconIndexAsync(string path)
    {
        return STADispatcher.InvokeAsync<(int iconIndex, int overlayIndex)?>(() =>
        {
            // Resolve through the Shell namespace (same as SHCreateItemFromParsingName) so
            // special folders like UserProfile get their virtual-folder icon index rather
            // than the generic filesystem folder index.
            ITEMIDLIST* pidl = null;
            SHFILEINFOW shfi = default;
            try
            {
                HRESULT hr = PInvoke.SHParseDisplayName(path, null, out pidl, 0);
                if (hr.Failed || pidl is null)
                    return null;

                SHGFI_FLAGS flags = SHGFI_FLAGS.SHGFI_PIDL
                    | SHGFI_FLAGS.SHGFI_OVERLAYINDEX
                    // OverlayIndex requires Icon to be passed too
                    | SHGFI_FLAGS.SHGFI_ICON;

                // Since we use SHGFI_ICON, we don't need SHGFI_SYSICONINDEX
                // flags |= SHGFI_FLAGS.SHGFI_SYSICONINDEX;

                nuint res = PInvoke.SHGetFileInfo(
                    (PCWSTR)(char*)pidl, default, &shfi, (uint)sizeof(SHFILEINFOW), flags);
                if (res == 0)
                    return null;
            }
            finally
            {
                if (!shfi.hIcon.IsNull)
                    PInvoke.DestroyIcon(shfi.hIcon);

                if (pidl is not null)
                    PInvoke.CoTaskMemFree(pidl);
            }

            int baseIndex = shfi.iIcon & 0x00FFFFFF;
            int overlayIndex = (shfi.iIcon >> 24) & 0x000000FF;
            return (baseIndex, overlayIndex);
        });
    }

    /// <summary>
    /// Extracts an icon from the specified file by index or negative resource ID.
    /// </summary>
    /// <param name="filePath">The path to the executable, DLL, or icon file.</param>
    /// <param name="iconIndex">Zero-based icon index or negative resource ID.</param>
    /// <param name="width">Width in physical device pixels.</param>
    /// <param name="height">Height in physical device pixels.</param>
    /// <returns>The extracted icon, or null if extraction failed.</returns>
    public static BitmapSource? ExtractIcon(string filePath, int iconIndex, int width, int height)
    {
        Span<HICON> icons = stackalloc HICON[1];
        uint res = PInvoke.PrivateExtractIcons(filePath, iconIndex, width, height, icons, default);

        HICON hIcon = icons[0];
        if (res == 0 || res == uint.MaxValue || hIcon.IsNull)
            return null;

        try
        {
            BitmapSource bitmap = Imaging.CreateBitmapSourceFromHIcon(
                hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

            bitmap.Freeze();
            return bitmap;
        }
        finally
        {
            PInvoke.DestroyIcon(hIcon);
        }
    }
}

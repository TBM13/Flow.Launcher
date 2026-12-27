using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Controls;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;
using Windows.Win32.UI.WindowsAndMessaging;

namespace PowerLauncher.Interop.Shell;

/// <summary>
/// Represents a single entry extracted from a native Windows shell <c>HMENU</c>.
/// </summary>
public sealed class ShellMenuItem
{
    public static ShellMenuItem Separator { get; } = new() { IsSeparator = true };

    public bool IsSeparator { get; init; }
    public string Header { get; init; } = string.Empty;
    public string? InputGestureText { get; init; }
    public uint CommandId { get; init; }
    public bool IsEnabled { get; init; } = true;
    public bool IsBold { get; init; }
    public bool IsChecked { get; init; }
    public BitmapSource? Icon { get; init; }
    public nint SubMenuHandle { get; init; }
    public int SubMenuPosition { get; init; }
    public bool HasSubMenu => SubMenuHandle != 0;
}

/// <summary>
/// Holds a live Windows shell <see cref="IContextMenu"/> and its hidden <c>HMENU</c> so items,
/// icons, lazy submenus, and command invocations can be presented inside a custom WPF menu.
/// <para/>
/// Must be created, queried, invoked, and disposed on the same STA thread.
/// </summary>
public sealed unsafe class ShellContextMenuSession : IDisposable
{
    private const uint CMD_FIRST = 1;
    private const uint CMD_LAST = 30000;
    private const nint HbmMenuCallback = -1;
    private const nuint MaxSystemBitmapSentinel = 11;
    private const int MinCallbackIconSize = 8;
    private const int MaxCallbackIconSize = 64;
    private const int MaxBitmapIconSize = 256;

    private IContextMenu? _contextMenu;
    private IContextMenu2? _contextMenu2;
    private IContextMenu3? _contextMenu3;
    private HMENU _rootMenu;
    private readonly string _parentFolderPath;
    private readonly HashSet<nint> _initializedSubMenus = [];
    private bool _disposed;

    public IReadOnlyList<ShellMenuItem> Items { get; }

    private ShellContextMenuSession(
        IContextMenu contextMenu,
        HMENU rootMenu,
        string parentFolderPath)
    {
        _contextMenu = contextMenu;
        _contextMenu2 = contextMenu as IContextMenu2;
        _contextMenu3 = contextMenu as IContextMenu3;
        _rootMenu = rootMenu;
        _parentFolderPath = parentFolderPath;

        Items = ExtractMenuItems(rootMenu);
    }

    /// <summary>
    /// Creates a shell context menu session for the given file, directory, or drive path.
    /// Returns <see langword="null"/> if the path is invalid or no shell menu could be queried.
    /// </summary>
    /// <remarks>
    /// Must be called on an STA thread.
    /// Note that Windows disables third-party shell extensions when the app is running elevated.
    /// </remarks>
    public static ShellContextMenuSession? Create(string path, bool showExtendedMenu, nint ownerWindowHandle = 0)
    {
        if (!TrySplitPath(path, out string? parentPath, out string? itemName))
            return null;

        HWND ownerWindow = new((void*)ownerWindowHandle);
        ITEMIDLIST* pidl = null;
        HMENU menu = default;

        try
        {
            if (!TryResolveShellItem(parentPath, itemName, out IShellFolder? parentFolder, out string? parentFolderPath, out pidl)
                || !TryGetContextMenu(parentFolder, pidl, ownerWindow, out IContextMenu? contextMenu))
            {
                return null;
            }

            menu = PInvoke.CreatePopupMenu();
            if (menu.IsNull)
                return null;

            uint flags = PInvoke.CMF_EXPLORE | PInvoke.CMF_NORMAL;
            if (showExtendedMenu)
                flags |= PInvoke.CMF_EXTENDEDVERBS;

            contextMenu.QueryContextMenu(menu, 0, CMD_FIRST, CMD_LAST, flags)
                .ThrowOnFailure();

            ShellContextMenuSession session = new(contextMenu, menu, parentFolderPath);
            menu = default; // Ownership transferred to session
            return session;
        }
        finally
        {
            if (!menu.IsNull)
                PInvoke.DestroyMenu(menu);

            if (pidl is not null)
                PInvoke.CoTaskMemFree(pidl);
        }
    }

    /// <summary>
    /// Initializes a lazy submenu via <c>WM_INITMENUPOPUP</c> (once) and extracts its items.
    /// </summary>
    public IReadOnlyList<ShellMenuItem> GetSubMenuItems(nint subMenuHandle, int position)
    {
        if (_disposed || subMenuHandle == 0)
            return [];

        HMENU subMenu = new((void*)subMenuHandle);
        if (_initializedSubMenus.Add(subMenuHandle))
        {
            try
            {
                DispatchMenuMessage(PInvoke.WM_INITMENUPOPUP, (nuint)subMenuHandle, position & 0xFFFF);
            }
            catch
            {
                // Some extensions return failure or throw even after populating the submenu
            }
        }

        return ExtractMenuItems(subMenu);
    }

    /// <summary>
    /// Attempts to retrieve the canonical language-independent verb for a shell command ID.
    /// </summary>
    public string? TryGetVerb(uint commandId)
    {
        if (_disposed || _contextMenu is null || commandId < CMD_FIRST || commandId > CMD_LAST)
            return null;

        try
        {
            Span<char> buffer = stackalloc char[256];
            buffer.Clear();
            fixed (char* pBuffer = buffer)
            {
                HRESULT hr = _contextMenu.GetCommandString(
                    commandId - CMD_FIRST,
                    PInvoke.GCS_VERBW,
                    null,
                    new PSTR((byte*)pBuffer),
                    (uint)buffer.Length);

                if (hr.Failed)
                    return null;
            }

            int nullIndex = buffer.IndexOf('\0');
            ReadOnlySpan<char> verb = nullIndex >= 0 ? buffer[..nullIndex] : buffer;
            return verb.IsEmpty ? null : verb.ToString();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Invokes a shell command by its menu ID.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> if the command was invoked; <see langword="false"/> if the session
    /// was already disposed, the command ID was invalid, or the user canceled a shell/UAC prompt.
    /// </returns>
    public bool InvokeCommand(uint commandId, Point screenPoint, nint ownerWindowHandle = 0)
    {
        if (_disposed || _contextMenu is null || commandId < CMD_FIRST || commandId > CMD_LAST)
            return false;

        HWND ownerWindow = ownerWindowHandle != 0
            ? new HWND((void*)ownerWindowHandle)
            : PInvoke.GetForegroundWindow();

        fixed (char* pFolder = _parentFolderPath)
        {
            nuint cmdOffset = commandId - CMD_FIRST;
            ModifierKeys modifiers = Keyboard.Modifiers;
            CMINVOKECOMMANDINFOEX invoke = new()
            {
                cbSize = (uint)sizeof(CMINVOKECOMMANDINFOEX),
                hwnd = ownerWindow,
                lpVerb = new PCSTR((byte*)cmdOffset),
                lpVerbW = new PCWSTR((char*)cmdOffset),
                lpDirectoryW = pFolder,
                // CMIC_MASK_UNICODE and SEE_MASK_UNICODE share the same SDK value (0x4000)
                fMask = PInvoke.SEE_MASK_UNICODE | PInvoke.CMIC_MASK_PTINVOKE |
                        (modifiers.HasFlag(ModifierKeys.Control) ? PInvoke.CMIC_MASK_CONTROL_DOWN : 0) |
                        (modifiers.HasFlag(ModifierKeys.Shift) ? PInvoke.CMIC_MASK_SHIFT_DOWN : 0),
                ptInvoke = screenPoint,
                nShow = (int)SHOW_WINDOW_CMD.SW_SHOWNORMAL
            };

            HRESULT hr = _contextMenu.InvokeCommand((CMINVOKECOMMANDINFO*)&invoke);
            if (hr == PInvoke.HRESULT_FROM_WIN32(WIN32_ERROR.ERROR_CANCELLED) || hr == HRESULT.E_ABORT)
                return false;

            hr.ThrowOnFailure();
            return true;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _initializedSubMenus.Clear();

        if (!_rootMenu.IsNull)
        {
            PInvoke.DestroyMenu(_rootMenu);
            _rootMenu = default;
        }

        _contextMenu3 = null;
        _contextMenu2 = null;
        _contextMenu = null;
    }

    private List<ShellMenuItem> ExtractMenuItems(HMENU menu)
    {
        int count = PInvoke.GetMenuItemCount(menu);
        if (count <= 0)
            return [];

        List<ShellMenuItem> items = new(count);
        for (int i = 0; i < count; i++)
        {
            MENUITEMINFOW mii = new()
            {
                cbSize = (uint)sizeof(MENUITEMINFOW),
                fMask = MENU_ITEM_MASK.MIIM_ID
                    | MENU_ITEM_MASK.MIIM_FTYPE
                    | MENU_ITEM_MASK.MIIM_STATE
                    | MENU_ITEM_MASK.MIIM_SUBMENU
                    | MENU_ITEM_MASK.MIIM_BITMAP
                    | MENU_ITEM_MASK.MIIM_CHECKMARKS
                    | MENU_ITEM_MASK.MIIM_STRING
                    | MENU_ITEM_MASK.MIIM_DATA
            };

            if (!PInvoke.GetMenuItemInfo(menu, (uint)i, true, &mii))
                continue;

            if ((mii.fType & MENU_ITEM_TYPE.MFT_SEPARATOR) != 0)
            {
                items.Add(ShellMenuItem.Separator);
                continue;
            }

            if (mii.cch == 0)
                continue;

            string? rawText = ReadMenuItemText(menu, (uint)i, mii.cch);
            if (string.IsNullOrWhiteSpace(rawText))
                continue;

            ParseMenuText(rawText, out string header, out string? gestureText);
            if (string.IsNullOrWhiteSpace(header))
                continue;

            BitmapSource? icon = ExtractItemIcon(menu, in mii);

            items.Add(new ShellMenuItem
            {
                Header = header,
                InputGestureText = gestureText,
                CommandId = mii.wID,
                IsEnabled = (mii.fState & (MENU_ITEM_STATE.MFS_DISABLED | MENU_ITEM_STATE.MFS_GRAYED)) == 0,
                IsBold = (mii.fState & MENU_ITEM_STATE.MFS_DEFAULT) != 0,
                IsChecked = (mii.fState & MENU_ITEM_STATE.MFS_CHECKED) != 0,
                Icon = icon,
                SubMenuHandle = (nint)mii.hSubMenu.Value,
                SubMenuPosition = i
            });
        }

        return items;
    }

    private static string? ReadMenuItemText(HMENU menu, uint position, uint length)
    {
        int bufferLength = checked((int)length + 1);
        char[]? rented = null;
        try
        {
            Span<char> buffer = bufferLength <= 256
                ? stackalloc char[bufferLength]
                : (rented = ArrayPool<char>.Shared.Rent(bufferLength)).AsSpan(0, bufferLength);

            fixed (char* pBuffer = buffer)
            {
                MENUITEMINFOW textInfo = new()
                {
                    cbSize = (uint)sizeof(MENUITEMINFOW),
                    fMask = MENU_ITEM_MASK.MIIM_STRING,
                    dwTypeData = new PWSTR(pBuffer),
                    cch = (uint)bufferLength
                };

                if (!PInvoke.GetMenuItemInfo(menu, position, true, &textInfo) || textInfo.cch == 0)
                    return null;

                return new string(pBuffer, 0, (int)textInfo.cch);
            }
        }
        finally
        {
            if (rented is not null)
                ArrayPool<char>.Shared.Return(rented);
        }
    }

    private BitmapSource? ExtractItemIcon(HMENU parentMenu, in MENUITEMINFOW mii)
    {
        if (TryExtractBitmapHandle(parentMenu, mii.hbmpItem, mii.wID, mii.dwItemData) is { } itemBitmap)
            return itemBitmap;

        // Pre-Vista shell extensions (e.g. Microsoft Defender's shellext.dll) use SetMenuItemBitmaps,
        // which populates hbmpUnchecked / hbmpChecked instead of hbmpItem.
        bool isChecked = (mii.fState & MENU_ITEM_STATE.MFS_CHECKED) != 0;
        HBITMAP checkmarkBitmap = isChecked
            ? (!mii.hbmpChecked.IsNull ? mii.hbmpChecked : mii.hbmpUnchecked)
            : (!mii.hbmpUnchecked.IsNull ? mii.hbmpUnchecked : mii.hbmpChecked);

        return TryExtractBitmapHandle(parentMenu, checkmarkBitmap, mii.wID, mii.dwItemData);
    }

    private BitmapSource? TryExtractBitmapHandle(HMENU parentMenu, HBITMAP bitmapHandle, uint itemId, nuint itemData)
    {
        nint hbmpValue = (nint)bitmapHandle.Value;
        if (hbmpValue == 0)
            return null;

        if (hbmpValue == HbmMenuCallback)
            return RenderCallbackIcon(parentMenu, itemId, itemData);

        if ((nuint)hbmpValue <= MaxSystemBitmapSentinel)
            return null;

        return ConvertHBitmapToBitmapSource(bitmapHandle);
    }

    private BitmapSource? RenderCallbackIcon(HMENU parentMenu, uint itemId, nuint itemData)
    {
        if (_contextMenu2 is null && _contextMenu3 is null)
            return null;

        HDC memDc = default;
        HBITMAP dib = default;
        HGDIOBJ oldObj = default;
        uint[]? rentedBlack = null;
        uint[]? rentedOutput = null;

        try
        {
            int defaultWidth = Math.Clamp(PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSMICON), 16, 48);
            int defaultHeight = Math.Clamp(PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYSMICON), 16, 48);

            MEASUREITEMSTRUCT mis = new()
            {
                CtlType = DRAWITEMSTRUCT_CTL_TYPE.ODT_MENU,
                itemID = itemId,
                itemWidth = (uint)defaultWidth,
                itemHeight = (uint)defaultHeight,
                itemData = itemData
            };

            DispatchMenuMessage(PInvoke.WM_MEASUREITEM, 0, (nint)(&mis));

            int width = mis.itemWidth is >= MinCallbackIconSize and <= MaxCallbackIconSize
                ? (int)mis.itemWidth
                : defaultWidth;
            int height = mis.itemHeight is >= MinCallbackIconSize and <= MaxCallbackIconSize
                ? (int)mis.itemHeight
                : defaultHeight;

            memDc = PInvoke.CreateCompatibleDC(default);
            if (memDc.IsNull)
                return null;

            BITMAPINFO bmi = default;
            bmi.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
            bmi.bmiHeader.biWidth = width;
            bmi.bmiHeader.biHeight = -height; // top-down
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = (uint)BI_COMPRESSION.BI_RGB;

            void* bits = null;
            dib = PInvoke.CreateDIBSection(memDc, &bmi, DIB_USAGE.DIB_RGB_COLORS, &bits, default, 0);
            if (dib.IsNull || bits is null)
                return null;

            oldObj = PInvoke.SelectObject(memDc, dib);

            int pixelCount = checked(width * height);
            Span<uint> dibPixels = new(bits, pixelCount);

            DRAWITEMSTRUCT dis = new()
            {
                CtlType = DRAWITEMSTRUCT_CTL_TYPE.ODT_MENU,
                itemID = itemId,
                itemAction = ODA_FLAGS.ODA_DRAWENTIRE,
                hwndItem = new HWND(parentMenu.Value),
                hDC = memDc,
                rcItem = new RECT { left = 0, top = 0, right = width, bottom = height },
                itemData = itemData
            };

            // Pass 1: paint onto black background
            dibPixels.Fill(0x00000000u);
            DispatchMenuMessage(PInvoke.WM_DRAWITEM, 0, (nint)(&dis));
            _ = PInvoke.GdiFlush();

            // If the shell extension painted real alpha directly, use it as-is.
            if (TryDetectAlphaFormat(dibPixels, out PixelFormat directFormat))
                return CreateFrozenBitmap(width, height, directFormat, bits, pixelCount * 4);

            // Legacy GDI painting leaves alpha=0 on every pixel; save the black pass and render
            // a second time onto white in the same DIB to recover exact Porter-Duff alpha.
            rentedBlack = ArrayPool<uint>.Shared.Rent(pixelCount);
            dibPixels.CopyTo(rentedBlack);

            dibPixels.Fill(0x00FFFFFFu);
            DispatchMenuMessage(PInvoke.WM_DRAWITEM, 0, (nint)(&dis));
            _ = PInvoke.GdiFlush();

            rentedOutput = ArrayPool<uint>.Shared.Rent(pixelCount);
            if (!RecoverPorterDuffAlpha(rentedBlack.AsSpan(0, pixelCount), dibPixels, rentedOutput.AsSpan(0, pixelCount)))
                return null;

            fixed (uint* pOutput = rentedOutput)
                return CreateFrozenBitmap(width, height, PixelFormats.Pbgra32, pOutput, pixelCount * 4);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (rentedBlack is not null)
                ArrayPool<uint>.Shared.Return(rentedBlack);
            if (rentedOutput is not null)
                ArrayPool<uint>.Shared.Return(rentedOutput);
            if (!oldObj.IsNull)
                _ = PInvoke.SelectObject(memDc, oldObj);
            if (!dib.IsNull)
                _ = PInvoke.DeleteObject(dib);
            if (!memDc.IsNull)
                _ = PInvoke.DeleteDC(memDc);
        }
    }

    private static BitmapSource? ConvertHBitmapToBitmapSource(HBITMAP hBitmap)
    {
        uint[]? rentedPixels = null;
        try
        {
            BITMAP bmp = default;
            if (PInvoke.GetObject(hBitmap, sizeof(BITMAP), &bmp) == 0)
                return null;

            int width = bmp.bmWidth;
            int height = Math.Abs(bmp.bmHeight);
            if (width <= 0 || height <= 0 || width > MaxBitmapIconSize || height > MaxBitmapIconSize)
                return null;

            HDC screenDc = PInvoke.GetDC(HWND.Null);
            if (screenDc.IsNull)
                return null;

            try
            {
                int pixelCount = checked(width * height);
                rentedPixels = ArrayPool<uint>.Shared.Rent(pixelCount);

                BITMAPINFO bmi = default;
                bmi.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
                bmi.bmiHeader.biWidth = width;
                bmi.bmiHeader.biHeight = -height; // top-down
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = (uint)BI_COMPRESSION.BI_RGB;

                fixed (uint* pPixels = rentedPixels)
                {
                    if (PInvoke.GetDIBits(screenDc, hBitmap, 0, (uint)height, pPixels, &bmi, DIB_USAGE.DIB_RGB_COLORS) == 0)
                        return null;

                    PixelFormat format = TryDetectAlphaFormat(rentedPixels.AsSpan(0, pixelCount), out PixelFormat alphaFormat)
                        ? alphaFormat
                        : PixelFormats.Bgr32;

                    return CreateFrozenBitmap(width, height, format, pPixels, pixelCount * 4);
                }
            }
            finally
            {
                _ = PInvoke.ReleaseDC(HWND.Null, screenDc);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (rentedPixels is not null)
                ArrayPool<uint>.Shared.Return(rentedPixels);
        }
    }

    private static bool TryDetectAlphaFormat(ReadOnlySpan<uint> pixels, out PixelFormat format)
    {
        bool hasAlpha = false;
        bool isPremultiplied = true;

        for (int i = 0; i < pixels.Length; i++)
        {
            uint px = pixels[i];
            byte a = (byte)(px >> 24);
            if (a != 0)
                hasAlpha = true;

            if (isPremultiplied)
            {
                byte r = (byte)(px >> 16);
                byte g = (byte)(px >> 8);
                byte b = (byte)px;
                if (r > a || g > a || b > a)
                    isPremultiplied = false;
            }
        }

        if (!hasAlpha)
        {
            format = default;
            return false;
        }

        format = isPremultiplied ? PixelFormats.Pbgra32 : PixelFormats.Bgra32;
        return true;
    }

    internal static bool RecoverPorterDuffAlpha(
        ReadOnlySpan<uint> blackPixels,
        ReadOnlySpan<uint> whitePixels,
        Span<uint> outputPixels)
    {
        bool anyVisible = false;
        int count = Math.Min(Math.Min(blackPixels.Length, whitePixels.Length), outputPixels.Length);

        for (int i = 0; i < count; i++)
        {
            uint bPx = blackPixels[i];
            uint wPx = whitePixels[i];

            int bR = (int)((bPx >> 16) & 0xFF);
            int bG = (int)((bPx >> 8) & 0xFF);
            int bB = (int)(bPx & 0xFF);

            int wR = (int)((wPx >> 16) & 0xFF);
            int wG = (int)((wPx >> 8) & 0xFF);
            int wB = (int)(wPx & 0xFF);

            // Porter-Duff "over": outWhite - outBlack = 255 - alpha => alpha = 255 - (outWhite - outBlack)
            int diffR = Math.Clamp(wR - bR, 0, 255);
            int diffG = Math.Clamp(wG - bG, 0, 255);
            int diffB = Math.Clamp(wB - bB, 0, 255);
            int alpha = 255 - (diffR + diffG + diffB + 1) / 3;

            if (alpha <= 0)
            {
                outputPixels[i] = 0;
                continue;
            }

            anyVisible = true;
            int pr = Math.Min(bR, alpha);
            int pg = Math.Min(bG, alpha);
            int pb = Math.Min(bB, alpha);
            outputPixels[i] = (uint)((alpha << 24) | (pr << 16) | (pg << 8) | pb);
        }

        return anyVisible;
    }

    private static BitmapSource CreateFrozenBitmap(int width, int height, PixelFormat format, void* pixels, int bufferSize)
    {
        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, format, null, (nint)pixels, bufferSize, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private void DispatchMenuMessage(uint message, nuint wParam, nint lParam)
    {
        if (_contextMenu3 is not null)
        {
            LRESULT result = default;
            HRESULT hr = _contextMenu3.HandleMenuMsg2(message, wParam, lParam, &result);
            if (!hr.Failed)
                return;
        }

        _ = _contextMenu2?.HandleMenuMsg(message, wParam, lParam);
    }

    internal static void ParseMenuText(
        ReadOnlySpan<char> rawText,
        out string header,
        out string? gestureText)
    {
        int tabIndex = rawText.IndexOf('\t');
        ReadOnlySpan<char> labelPart;
        if (tabIndex >= 0)
        {
            labelPart = rawText[..tabIndex];
            ReadOnlySpan<char> gestureSpan = rawText[(tabIndex + 1)..].Trim();
            gestureText = gestureSpan.IsEmpty ? null : gestureSpan.ToString();
        }
        else
        {
            labelPart = rawText;
            gestureText = null;
        }

        header = StripWin32Mnemonics(labelPart.Trim());
    }

    internal static string StripWin32Mnemonics(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || !text.Contains('&'))
            return text.ToString();

        StringBuilder sb = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '&')
            {
                if (i + 1 < text.Length && text[i + 1] == '&')
                {
                    sb.Append('&');
                    i++;
                }
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    internal static bool TrySplitPath(
        string? path,
        [NotNullWhen(true)] out string? parentPath,
        [NotNullWhen(true)] out string? itemName)
    {
        parentPath = null;
        itemName = null;

        if (string.IsNullOrWhiteSpace(path))
            return false;

        string trimmed = Path.TrimEndingDirectorySeparator(path);
        string? dir = Path.GetDirectoryName(trimmed);
        if (dir is not null)
        {
            string name = Path.GetFileName(trimmed);
            if (string.IsNullOrEmpty(name))
                return false;

            parentPath = dir;
            itemName = name;
            return true;
        }

        // Drive root such as "C:\" or "C:"
        if (trimmed.Length >= 2 && trimmed[1] == ':' && char.IsAsciiLetter(trimmed[0]))
        {
            parentPath = $"::{PInvoke.CLSID_MyComputer:B}";
            itemName = trimmed.EndsWith(Path.DirectorySeparatorChar)
                ? trimmed
                : trimmed + Path.DirectorySeparatorChar;
            return true;
        }

        return false;
    }

    private static bool TryGetDesktopRelativePath(
        string folderPath,
        [NotNullWhen(true)] out string? relativePath)
    {
        relativePath = null;
        if (string.IsNullOrWhiteSpace(folderPath) || folderPath.StartsWith("::", StringComparison.Ordinal))
            return false;

        ReadOnlySpan<char> normalizedFolder = Path.TrimEndingDirectorySeparator(folderPath.AsSpan());
        return TryGetRelativePathUnderRoot(
                normalizedFolder,
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                out relativePath)
            || TryGetRelativePathUnderRoot(
                normalizedFolder,
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                out relativePath);
    }

    internal static bool TryGetDesktopRelativePath(
        string folderPath,
        string userDesktopPath,
        string commonDesktopPath,
        [NotNullWhen(true)] out string? relativePath)
    {
        relativePath = null;
        if (string.IsNullOrWhiteSpace(folderPath))
            return false;

        ReadOnlySpan<char> normalizedFolder = Path.TrimEndingDirectorySeparator(folderPath.AsSpan());
        return TryGetRelativePathUnderRoot(normalizedFolder, userDesktopPath, out relativePath)
            || TryGetRelativePathUnderRoot(normalizedFolder, commonDesktopPath, out relativePath);
    }

    private static bool TryGetRelativePathUnderRoot(
        ReadOnlySpan<char> normalizedFolder,
        string rootPath,
        [NotNullWhen(true)] out string? relativePath)
    {
        relativePath = null;
        if (string.IsNullOrWhiteSpace(rootPath))
            return false;

        ReadOnlySpan<char> normalizedRoot = Path.TrimEndingDirectorySeparator(rootPath.AsSpan());
        if (normalizedFolder.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            relativePath = string.Empty;
            return true;
        }

        if (normalizedFolder.Length > normalizedRoot.Length
            && normalizedFolder.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            && (normalizedFolder[normalizedRoot.Length] == Path.DirectorySeparatorChar
                || normalizedFolder[normalizedRoot.Length] == Path.AltDirectorySeparatorChar))
        {
            relativePath = normalizedFolder[(normalizedRoot.Length + 1)..].ToString();
            return true;
        }

        return false;
    }

    private static bool TryGetContextMenu(
        IShellFolder parentFolder,
        ITEMIDLIST* pidl,
        HWND ownerWindow,
        [NotNullWhen(true)] out IContextMenu? contextMenu)
    {
        contextMenu = null;
        try
        {
            ITEMIDLIST* pidlCopy = pidl;
            Guid iid = typeof(IContextMenu).GUID;
            HRESULT hr = parentFolder.GetUIObjectOf(
                ownerWindow,
                1,
                &pidlCopy,
                &iid,
                null,
                out object result);

            if (hr.Succeeded && result is IContextMenu resultContextMenu)
            {
                contextMenu = resultContextMenu;
                return true;
            }
        }
        catch
        {
            // GetUIObjectOf may throw on marshaling or shell extension errors
        }

        return false;
    }

    private static bool TryResolveShellItem(
        string parentPath,
        string itemName,
        [NotNullWhen(true)] out IShellFolder? parentFolder,
        [NotNullWhen(true)] out string? parentFolderPath,
        out ITEMIDLIST* childPidl)
    {
        parentFolder = null;
        parentFolderPath = null;
        childPidl = null;

        if (PInvoke.SHGetDesktopFolder(out IShellFolder desktop).Failed)
            return false;

        // Items on or under the user/public Desktop should be resolved relative to the
        // shell Desktop root (SHGetDesktopFolder) rather than via the full filesystem path
        // ("This PC -> C: -> Users -> ... -> Desktop"), so Windows matches Desktop-rooted
        // ShellBags and folder types (e.g. Directory.Video for "Cast to Device").
        if (TryGetDesktopRelativePath(parentPath, out string? desktopRelativeParent))
        {
            if (desktopRelativeParent.Length == 0)
            {
                if (TryParseChildPidl(desktop, itemName, out ITEMIDLIST* desktopChildPidl))
                {
                    try
                    {
                        string expectedPath = Path.Combine(parentPath, itemName);
                        if (TryGetParsingName(desktop, desktopChildPidl, out string? resolvedPath)
                            && PathsEqual(resolvedPath, expectedPath))
                        {
                            parentFolder = desktop;
                            parentFolderPath = parentPath;
                            childPidl = desktopChildPidl;
                            desktopChildPidl = null; // Ownership transferred to caller
                            return true;
                        }
                    }
                    finally
                    {
                        if (desktopChildPidl is not null)
                            PInvoke.CoTaskMemFree(desktopChildPidl);
                    }
                }
            }
            else if (TryBindFolder(desktop, desktopRelativeParent, expectedPath: parentPath, out parentFolder, out parentFolderPath))
            {
                if (TryParseChildPidl(parentFolder, itemName, out childPidl))
                    return true;

                parentFolder = null;
                parentFolderPath = null;
            }
        }

        if (!TryBindFolder(desktop, parentPath, expectedPath: null, out parentFolder, out parentFolderPath))
            return false;

        return TryParseChildPidl(parentFolder, itemName, out childPidl);
    }

    private static bool TryParseChildPidl(IShellFolder parentFolder, string name, out ITEMIDLIST* pidl)
    {
        pidl = null;
        fixed (char* pName = name)
        {
            uint attrs = 0;
            ITEMIDLIST* parsedPidl = null;
            HRESULT hr = parentFolder.ParseDisplayName(HWND.Null, null, pName, null, &parsedPidl, ref attrs);
            if (hr.Failed || parsedPidl is null)
            {
                if (parsedPidl is not null)
                    PInvoke.CoTaskMemFree(parsedPidl);
                return false;
            }

            pidl = parsedPidl;
            return true;
        }
    }

    private static bool TryBindFolder(
        IShellFolder desktop,
        string parsePath,
        string? expectedPath,
        [NotNullWhen(true)] out IShellFolder? folder,
        [NotNullWhen(true)] out string? folderPath)
    {
        folder = null;
        folderPath = null;

        ITEMIDLIST* pidl = null;
        fixed (char* pPath = parsePath)
        {
            uint attrs = 0;
            HRESULT hr = desktop.ParseDisplayName(HWND.Null, null, pPath, null, &pidl, ref attrs);
            if (hr.Failed || pidl is null)
            {
                if (pidl is not null)
                    PInvoke.CoTaskMemFree(pidl);
                return false;
            }
        }

        try
        {
            if (!TryGetParsingName(desktop, pidl, out string? resolvedPath))
                return false;

            if (expectedPath is not null && !PathsEqual(resolvedPath, expectedPath))
                return false;

            if (desktop.BindToObject(*pidl, null, out IShellFolder shellFolder).Failed)
                return false;

            folder = shellFolder;
            folderPath = resolvedPath;
            return true;
        }
        finally
        {
            PInvoke.CoTaskMemFree(pidl);
        }
    }

    private static bool TryGetParsingName(
        IShellFolder desktop,
        ITEMIDLIST* pidl,
        [NotNullWhen(true)] out string? parsingName)
    {
        parsingName = null;
        STRRET strRet = default;
        if (desktop.GetDisplayNameOf(pidl, SHGDNF.SHGDN_FORPARSING, &strRet).Failed)
            return false;

        PWSTR pName = default;
        try
        {
            if (PInvoke.StrRetToStr(&strRet, pidl, &pName).Failed || pName.Value is null)
                return false;

            parsingName = pName.ToString();
            return !string.IsNullOrEmpty(parsingName);
        }
        finally
        {
            if (pName.Value is not null)
                PInvoke.CoTaskMemFree(pName.Value);
        }
    }

    private static bool PathsEqual(ReadOnlySpan<char> left, ReadOnlySpan<char> right) =>
        Path.TrimEndingDirectorySeparator(left).Equals(
            Path.TrimEndingDirectorySeparator(right),
            StringComparison.OrdinalIgnoreCase);
}

using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Flow.Launcher.Interop.Shell;

public static class ShellContextMenu
{
    private const uint CMD_FIRST = 1;
    private const uint CMD_LAST = 30000;
    private static int _contextMenuInvocationActive;
    private static readonly HashSet<nint> _openSubmenus = [];

    /// <summary>
    /// Indicates whether a native shell context menu is currently being displayed.
    /// </summary>
    public static bool IsContextMenuOpen { get; private set; }

    /// <summary>
    /// Whether to render the native context menu with the Windows 11 acrylic backdrop.
    /// Has no effect on older Windows versions.
    /// </summary>
    public static bool UseSystemBackdrop { get; set; } = true;

    /// <summary>
    /// Shows the Windows Explorer shell context menu for the given file, directory, or drive path.
    /// </summary>
    /// <remarks>
    /// Must be called from an STA thread.
    /// <para/>
    /// Note that Windows disables third-party extensions when the app is running as admin.
    /// </remarks>
    /// <param name="path">Path to the file, directory, or drive to show the context menu for</param>
    /// <param name="screenPoint">Screen coordinates where to show the menu</param>
    /// <param name="showExtendedMenu">Whether to show the extended context menu</param>
    public static unsafe void ShowContextMenu(string path, Point screenPoint, bool showExtendedMenu)
    {
        if (!TrySplitPath(path, out string? parentPath, out string? itemName))
            return;

        // Prevent multiple context menus from being opened simultaneously since it could cause issues
        if (Interlocked.CompareExchange(ref _contextMenuInvocationActive, 1, 0) != 0)
            return;

        ITEMIDLIST* pidl = null;
        HMENU menu = default;

        try
        {
            if (!TryGetParentFolder(parentPath, out IShellFolder? parentFolder, out string? parentFolderPath)
                || !TryParseChildPidl(parentFolder, itemName, out pidl)
                || !TryGetContextMenu(parentFolder, pidl, out IContextMenu? contextMenu))
            {
                return;
            }

            HWND ownerWindow = PInvoke.GetForegroundWindow();
            if (ownerWindow.IsNull)
                return;

            menu = PInvoke.CreatePopupMenu();

            uint flags = PInvoke.CMF_EXPLORE | PInvoke.CMF_NORMAL;
            if (showExtendedMenu)
                flags |= PInvoke.CMF_EXTENDEDVERBS;

            contextMenu.QueryContextMenu(menu, 0, CMD_FIRST, CMD_LAST, flags)
                .ThrowOnFailure();

            // Use the foreground window as owner for the popup menu
            IContextMenu2? contextMenu2 = contextMenu as IContextMenu2;
            IContextMenu3? contextMenu3 = contextMenu as IContextMenu3;
            HwndSource? ownerSource = HwndSource.FromHwnd((nint)ownerWindow);
            HMENU rootMenu = menu;
            nint menuMessageHook(nint _, int message, nint wParam, nint lParam, ref bool handled) =>
                HandleMenuMessage(rootMenu, contextMenu2, contextMenu3, (uint)message, wParam, lParam, ref handled);

            _openSubmenus.Clear();
            UnhookWindowsHookExSafeHandle? msgFilterHook = null;
            ownerSource?.AddHook(menuMessageHook);
            uint selectedCmd;
            IsContextMenuOpen = true;
            bool useBackdrop = UseSystemBackdrop && MenuBackdrop.IsSupported;
            try
            {
                msgFilterHook = PInvoke.SetWindowsHookEx(
                    WINDOWS_HOOK_ID.WH_MSGFILTER,
                    &MenuMessageFilterHook,
                    (SafeHandle?)null,
                    PInvoke.GetCurrentThreadId());

                if (useBackdrop)
                    MenuBackdrop.Begin();

                selectedCmd = (uint)PInvoke.TrackPopupMenuEx(
                    menu,
                    (uint)(TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD |
                           (useBackdrop ? TRACK_POPUP_MENU_FLAGS.TPM_NOANIMATION : 0)),
                    screenPoint.X,
                    screenPoint.Y,
                    ownerWindow,
                    null).Value;
            }
            finally
            {
                IsContextMenuOpen = false;
                msgFilterHook?.Dispose();
                if (useBackdrop)
                    MenuBackdrop.End();
                _openSubmenus.Clear();
                ownerSource?.RemoveHook(menuMessageHook);
            }

            if (selectedCmd != 0)
                InvokeCommand(contextMenu, selectedCmd, parentFolderPath, screenPoint, ownerWindow);
        }
        finally
        {
            try
            {
                if (menu != HMENU.Null)
                    PInvoke.DestroyMenu(menu);

                if (pidl is not null)
                    PInvoke.CoTaskMemFree(pidl);
            }
            finally
            {
                Interlocked.Exchange(ref _contextMenuInvocationActive, 0);
            }
        }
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

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe LRESULT MenuMessageFilterHook(int nCode, WPARAM wParam, LPARAM lParam)
    {
        if (nCode == (int)PInvoke.MSGF_MENU && _openSubmenus.Count == 0)
        {
            Windows.Win32.UI.WindowsAndMessaging.MSG* msg = (Windows.Win32.UI.WindowsAndMessaging.MSG*)lParam.Value;
            if (msg is not null
                && msg->message == PInvoke.WM_KEYDOWN
                && msg->wParam.Value == (nuint)VIRTUAL_KEY.VK_LEFT)
            {
                PInvoke.EndMenu();
                return new LRESULT(1);
            }
        }

        return PInvoke.CallNextHookEx(default, nCode, wParam, lParam);
    }

    private static unsafe nint HandleMenuMessage(
        HMENU rootMenu,
        IContextMenu2? contextMenu2,
        IContextMenu3? contextMenu3,
        uint message,
        nint wParam,
        nint lParam,
        ref bool handled)
    {
        if (message is PInvoke.WM_MENUSELECT or PInvoke.WM_ENTERIDLE)
        {
            MenuBackdrop.RefreshAll();
            return 0;
        }

        if (message == PInvoke.WM_UNINITMENUPOPUP)
        {
            _openSubmenus.Remove(wParam);
            return 0;
        }

        if (message == PInvoke.WM_INITMENUPOPUP && wParam != (nint)rootMenu.Value)
            _openSubmenus.Add(wParam);

        if (message is not (PInvoke.WM_DRAWITEM or PInvoke.WM_MEASUREITEM or PInvoke.WM_INITMENUPOPUP or PInvoke.WM_MENUCHAR))
            return 0;

        if (contextMenu3 is not null)
        {
            LRESULT result = default;
            HRESULT hr = contextMenu3.HandleMenuMsg2(message, (nuint)wParam, lParam, &result);
            if (!hr.Failed)
            {
                handled = true;
                return result.Value;
            }
        }

        if (contextMenu2 is not null)
        {
            HRESULT hr = contextMenu2.HandleMenuMsg(message, (nuint)wParam, lParam);
            if (!hr.Failed)
                handled = true;
        }

        return 0;
    }

    private static unsafe bool TryGetContextMenu(
        IShellFolder parentFolder, ITEMIDLIST* pidl, [NotNullWhen(true)] out IContextMenu? contextMenu)
    {
        contextMenu = null;
        try
        {
            ITEMIDLIST* pidlCopy = pidl;
            Guid iid = typeof(IContextMenu).GUID;
            parentFolder.GetUIObjectOf(
                HWND.Null,
                1,
                &pidlCopy,
                &iid,
                null,
                out object result).ThrowOnFailure();

            if (result is IContextMenu resultContextMenu)
            {
                contextMenu = resultContextMenu;
                return true;
            }
        }
        catch
        {
            // GetUIObjectOf throws on failure
        }

        return false;
    }

    private static unsafe void InvokeCommand(
        IContextMenu contextMenu, uint cmd, string folder, Point point, HWND ownerWindow)
    {
        if (cmd < CMD_FIRST || cmd > CMD_LAST)
            throw new ArgumentOutOfRangeException(nameof(cmd), "Command ID is out of range");

        fixed (char* pFolder = folder)
        {
            var cmdOffset = (nuint)(cmd - CMD_FIRST);
            var modifiers = Keyboard.Modifiers;
            CMINVOKECOMMANDINFOEX invoke = new()
            {
                cbSize = (uint)sizeof(CMINVOKECOMMANDINFOEX),
                hwnd = ownerWindow,
                lpVerb = new PCSTR((byte*)cmdOffset),
                lpVerbW = new PCWSTR((char*)cmdOffset),
                lpDirectoryW = pFolder,
                // CMIC_MASK_UNICODE and SEE_MASK_UNICODE share the same SDK value (0x4000)
                // cswin32 does not expose CMIC_MASK_UNICODE
                fMask = PInvoke.SEE_MASK_UNICODE | PInvoke.CMIC_MASK_PTINVOKE |
                        (modifiers.HasFlag(ModifierKeys.Control) ? PInvoke.CMIC_MASK_CONTROL_DOWN : 0) |
                        (modifiers.HasFlag(ModifierKeys.Shift) ? PInvoke.CMIC_MASK_SHIFT_DOWN : 0),
                ptInvoke = point,
                nShow = (int)SHOW_WINDOW_CMD.SW_SHOWNORMAL
            };

            HRESULT hr = contextMenu.InvokeCommand((CMINVOKECOMMANDINFO*)&invoke);
            if (hr == PInvoke.HRESULT_FROM_WIN32(WIN32_ERROR.ERROR_CANCELLED) || hr == HRESULT.E_ABORT)
                return;

            hr.ThrowOnFailure();
        }
    }

    private static unsafe bool TryParseChildPidl(IShellFolder parentFolder, string name, out ITEMIDLIST* pidl)
    {
        pidl = null;
        fixed (char* pName = name)
        {
            uint attrs = 0;
            ITEMIDLIST* parsedPidl = null;
            parentFolder.ParseDisplayName(HWND.Null, null, pName, null, &parsedPidl, ref attrs)
                .ThrowOnFailure();

            if (parsedPidl is null)
                return false;

            pidl = parsedPidl;
            return true;
        }
    }

    private static unsafe bool TryGetParentFolder(
        string folderPath,
        [NotNullWhen(true)] out IShellFolder? parentFolder,
        [NotNullWhen(true)] out string? parentFolderPath)
    {
        parentFolder = null;
        parentFolderPath = null;

        PInvoke.SHGetDesktopFolder(out IShellFolder desktop).ThrowOnFailure();

        fixed (char* pPath = folderPath)
        {
            ITEMIDLIST* pidl = null;
            uint attrs = 0;

            desktop.ParseDisplayName(HWND.Null, null, pPath, null, &pidl, ref attrs)
                .ThrowOnFailure();
            if (pidl is null)
                return false;

            try
            {
                STRRET strRet = default;
                desktop.GetDisplayNameOf(pidl, SHGDNF.SHGDN_FORPARSING, &strRet)
                    .ThrowOnFailure();

                PWSTR pName = default;
                try
                {
                    PInvoke.StrRetToStr(&strRet, pidl, &pName).ThrowOnFailure();
                    parentFolderPath = pName.ToString();
                }
                finally
                {
                    if (pName.Value is not null)
                        PInvoke.CoTaskMemFree(pName.Value);
                }

                desktop.BindToObject(*pidl, null, out IShellFolder shellFolder)
                    .ThrowOnFailure();
                parentFolder = shellFolder;
                return true;
            }
            finally
            {
                PInvoke.CoTaskMemFree(pidl);
            }
        }
    }
}

using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Flow.Launcher.Interop;
using Flow.Launcher.Interop.Files;
using Flow.Launcher.Interop.Programs;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.Plugin.Explorer.Views;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Plugin.Explorer.Search;

public class ResultManager(Settings settings, PluginInitContext context)
{
    private static readonly string CopyGestureText = new Hotkey(Key.C, ModifierKeys.Control).ToDisplayString();
    private const int ErrorCancelled = 1223;
    private static readonly string[] SizeUnits = ["B", "KB", "MB", "GB", "TB"];

    private readonly record struct CustomizableShellItem(string? Key, string? Header)
    {
        public bool IsSeparator => Key is null;
    }

    private readonly Settings _settings = settings;
    private readonly PluginInitContext _context = context;

    public static (bool, string) GetAutoCompleteText(string path, ResultType resultType)
        => GetAutoCompleteText(path, resultType, resolvedShortcutTarget: null);

    private static (bool, string) GetAutoCompleteText(string path, ResultType resultType, string? resolvedShortcutTarget)
    {
        if (resultType == ResultType.File)
        {
            if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                string? target = resolvedShortcutTarget ?? TryRetrieveShortcutTarget(path);
                if (!string.IsNullOrEmpty(target))
                {
                    path = target;
                    if (!path.EndsWith(Path.DirectorySeparatorChar)
                        && FileHelper.TryGetAttributes(path, out FileAttributes attrs)
                        && (attrs & FileAttributes.Directory) != 0)
                    {
                        path += Path.DirectorySeparatorChar;
                    }
                }
            }
        }
        else if (!path.EndsWith(Path.DirectorySeparatorChar))
            path += Path.DirectorySeparatorChar;

        return (true, path);
    }

    private static string? TryRetrieveShortcutTarget(string shortcutPath)
    {
        try
        {
            return ShortcutHelper.RetrieveTargetPath(shortcutPath);
        }
        catch
        {
            return null;
        }
    }

    public Result CreateResult(SearchResult result, bool isRecursive, bool addSelectedCount = true)
    {
        return result.Type switch
        {
            ResultType.Folder or ResultType.Volume =>
                CreateFolderResult(
                    GetDisplayName(result.FullPath),
                    isRecursive ? result.FullPath : string.Empty,
                    result.FullPath,
                    result.Score,
                    addSelectedCount),
            ResultType.File =>
                CreateFileResult(result.FullPath, isRecursive, result.Score, addSelectedCount),
            _ => throw new ArgumentOutOfRangeException(null)
        };
    }

    internal static string GetDisplayName(string path)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    internal IEnumerable<ContextMenuItem> LoadShellContextMenu(string path, ActionContext context)
    {
        ShellContextMenuSession? session = null;
        try
        {
            List<ContextMenuItem>? items = RunOnStaThread(() =>
            {
                session = ShellContextMenuSession.Create(
                    path,
                    context.ShowExtendedContextMenu,
                    GetOwnerWindowHandle());
                if (session is null)
                    return null;

                List<CustomizableShellItem>? customizableItems = context.ShowExtendedContextMenu ? [] : null;
                List<ContextMenuItem> mapped = MapShellItems(
                    session,
                    session.Items,
                    isTopLevel: true,
                    canRunAsAdmin: FileHelper.CanRunAsAdministrator(Path.GetExtension(path.AsSpan())),
                    customizableItems: customizableItems);

                if (customizableItems is { Count: > 0 })
                {
                    if (mapped.Count > 0)
                        mapped.Add(ContextMenuItem.Separator);

                    mapped.Add(new ContextMenuItem
                    {
                        Header = "Customize menu",
                        Glyph = "\uE713",
                        IsExtendedOnly = true,
                        LazySubItems = () => BuildCustomizeSubMenuItems(customizableItems)
                    });
                }

                return mapped;
            });

            if (session is null || items is null)
                return [];

            if (items.Count == 0)
            {
                DisposeSessionOnStaThread(session);
                return [];
            }

            return new OwnedContextMenuItems(items, new StaSessionGuard(session));
        }
        catch (Exception e)
        {
            if (session is not null)
                DisposeSessionOnStaThread(session);

            _context.Logger.LogError(e, $"Failed to load shell context menu for {path}");
            return [];
        }
    }

    private List<ContextMenuItem> MapShellItems(
        ShellContextMenuSession session,
        IReadOnlyList<ShellMenuItem> shellItems,
        bool isTopLevel,
        bool canRunAsAdmin = false,
        List<CustomizableShellItem>? customizableItems = null)
    {
        bool hasHiddenItems = isTopLevel && _settings.HiddenContextMenuItems.Count > 0;
        bool needKey = isTopLevel && (hasHiddenItems || customizableItems is not null);
        HashSet<string>? seenCustomizeKeys = customizableItems is not null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : null;

        List<ContextMenuItem> mapped = new(shellItems.Count);
        bool pendingSeparator = false;
        bool hasAddedItem = false;
        bool pendingCustomizeSeparator = false;
        bool hasAddedCustomizeItem = false;

        foreach (ShellMenuItem item in shellItems)
        {
            if (item.IsSeparator)
            {
                if (hasAddedItem)
                    pendingSeparator = true;
                if (hasAddedCustomizeItem)
                    pendingCustomizeSeparator = true;
                continue;
            }

            string? verb = null;
            if (isTopLevel && (!item.HasSubMenu || (needKey && item.CommandId != 0)))
                verb = session.TryGetVerb(item.CommandId);

            string? itemKey = needKey ? GetContextMenuItemKey(verb, item.Header) : null;

            if (customizableItems is not null && itemKey is not null && seenCustomizeKeys!.Add(itemKey))
            {
                if (pendingCustomizeSeparator)
                {
                    customizableItems.Add(default);
                    pendingCustomizeSeparator = false;
                }

                customizableItems.Add(new CustomizableShellItem(itemKey, item.Header));
                hasAddedCustomizeItem = true;
            }

            if (hasHiddenItems && itemKey is not null && IsContextMenuItemHidden(itemKey))
                continue;

            if (pendingSeparator)
            {
                mapped.Add(ContextMenuItem.Separator);
                pendingSeparator = false;
            }

            if (item.HasSubMenu)
            {
                nint subMenuHandle = item.SubMenuHandle;
                int subMenuPosition = item.SubMenuPosition;
                mapped.Add(new ContextMenuItem
                {
                    Header = item.Header,
                    InputGestureText = item.InputGestureText,
                    Icon = item.Icon,
                    IsEnabled = item.IsEnabled,
                    IsBold = item.IsBold,
                    IsChecked = item.IsChecked,
                    LazySubItems = () => RunOnStaThread(() =>
                        MapShellItems(session, session.GetSubMenuItems(subMenuHandle, subMenuPosition), isTopLevel: false))
                });
            }
            else
            {
                uint cmdId = item.CommandId;
                string? gestureText = ResolveShellInputGestureText(verb, item.InputGestureText, canRunAsAdmin);

                mapped.Add(new ContextMenuItem
                {
                    Header = item.Header,
                    InputGestureText = gestureText,
                    Icon = item.Icon,
                    IsEnabled = item.IsEnabled,
                    IsBold = item.IsBold,
                    IsChecked = item.IsChecked,
                    Action = actionContext => InvokeShellCommand(session, cmdId, actionContext.ResultPosition)
                });
            }

            hasAddedItem = true;
        }

        return mapped;
    }

    private List<ContextMenuItem> BuildCustomizeSubMenuItems(List<CustomizableShellItem> customizableItems)
    {
        List<ContextMenuItem> items = new(customizableItems.Count);
        foreach (CustomizableShellItem entry in customizableItems)
        {
            if (entry.IsSeparator)
            {
                items.Add(ContextMenuItem.Separator);
                continue;
            }

            string key = entry.Key!;
            items.Add(new ContextMenuItem
            {
                Header = entry.Header!,
                IsCheckable = true,
                IsChecked = !IsContextMenuItemHidden(key),
                StaysOpenOnClick = true,
                Action = _ =>
                {
                    ToggleHiddenContextMenuItem(key);
                    return false;
                }
            });
        }

        return items;
    }

    internal static string GetContextMenuItemKey(string? canonicalVerb, string header) =>
        !string.IsNullOrWhiteSpace(canonicalVerb)
            ? $"verb:{canonicalVerb.Trim()}"
            : $"header:{header.Trim()}";

    internal bool IsContextMenuItemHidden(string key)
    {
        foreach (string entry in _settings.HiddenContextMenuItems)
        {
            if (string.Equals(entry, key, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    internal bool ToggleHiddenContextMenuItem(string key)
    {
        int removed = _settings.HiddenContextMenuItems.RemoveAll(
            entry => string.Equals(entry, key, StringComparison.OrdinalIgnoreCase));

        bool isNowHidden;
        if (removed > 0)
        {
            isNowHidden = false;
        }
        else
        {
            _settings.HiddenContextMenuItems.Add(key);
            isNowHidden = true;
        }

        _context.Storage.SaveSettings<Settings>();
        return isNowHidden;
    }

    internal string? ResolveShellInputGestureText(
        string? canonicalVerb,
        string? existingGestureText,
        bool canRunAsAdmin = false)
    {
        if (string.Equals(canonicalVerb, "open", StringComparison.OrdinalIgnoreCase))
            return NavigationHotkeys.GetPrimaryHotkey(NavigationAction.Confirm).ToDisplayString();

        if (string.Equals(canonicalVerb, "copy", StringComparison.OrdinalIgnoreCase))
            return CopyGestureText;

        if (string.Equals(canonicalVerb, "copyaspath", StringComparison.OrdinalIgnoreCase))
        {
            Hotkey copyAsPlainTextHotkey = _context.Hotkeys.GetHotkey(CoreHotkeyIds.CopyAlternativeId);
            return copyAsPlainTextHotkey.IsValid ? copyAsPlainTextHotkey.ToDisplayString() : existingGestureText;
        }

        if (canRunAsAdmin && string.Equals(canonicalVerb, "runas", StringComparison.OrdinalIgnoreCase))
        {
            Hotkey runAsAdminHotkey = _context.Hotkeys.GetHotkey(Main.RunAsAdministratorHotkeyId);
            return runAsAdminHotkey.IsValid ? runAsAdminHotkey.ToDisplayString() : existingGestureText;
        }

        return existingGestureText;
    }

    private bool InvokeShellCommand(ShellContextMenuSession session, uint commandId, Point screenPosition)
    {
        try
        {
            return RunOnStaThread(() =>
            {
                System.Drawing.Point point = new((int)screenPosition.X, (int)screenPosition.Y);
                return session.InvokeCommand(commandId, point, GetOwnerWindowHandle());
            });
        }
        catch (Exception e)
        {
            _context.Logger.LogError(e, $"Failed to invoke shell context menu command {commandId}");
            return false;
        }
        finally
        {
            DisposeSessionOnStaThread(session);
        }
    }

    private static nint GetOwnerWindowHandle() =>
        WindowHelper.TryGetWindowHandle(Application.Current?.MainWindow);

    private static T RunOnStaThread<T>(Func<T> action)
    {
        if (Application.Current?.Dispatcher is { } dispatcher)
            return dispatcher.CheckAccess() ? action() : dispatcher.Invoke(action);

        return action();
    }

    private static void DisposeSessionOnStaThread(ShellContextMenuSession session)
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
            _ = dispatcher.BeginInvoke(session.Dispose);
        else
            session.Dispose();
    }

    private sealed class StaSessionGuard(ShellContextMenuSession session) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            DisposeSessionOnStaThread(session);
        }
    }

    internal Result CreateFolderResult(string title, string subtitle, string path, int score = 0, bool addSelectedCount = true)
    {
        return new Result
        {
            Title = title,
            IconOrGlyph = path,
            SubTitle = subtitle,
            AutocompleteText = GetAutoCompleteText(path, ResultType.Folder),
            CopyText = path,
            PreviewPanel = new Lazy<UserControl>(() => new PreviewPanel(_settings, _context, path, ResultType.Folder)),
            Action = _ =>
            {
                OpenFolder(path);
                return true;
            },
            Score = score,
            AddSelectedCount = addSelectedCount,
            ToolTip = path,
            ContextData = new SearchResult { Type = ResultType.Folder, FullPath = path }
        };
    }

    internal Result CreateDriveSpaceDisplayResult(string path, int score = 500)
        => CreateDriveResult(GetDriveEntry(path), score, addSelectedCount: false);

    internal Result CreateDriveResult(DriveEntry drive, int score = 0, bool addSelectedCount = false)
    {
        return new Result
        {
            Title = drive.Title,
            SubTitle = drive.SubTitle,
            AutocompleteText = GetAutoCompleteText(drive.Path, ResultType.Volume),
            CopyText = drive.Path,
            IconOrGlyph = drive.Path,
            Score = score,
            AddSelectedCount = addSelectedCount,
            Action = _ =>
            {
                OpenFolder(drive.Path);
                return true;
            },
            ToolTip = drive.Path,
            ContextData = new SearchResult { Type = ResultType.Volume, FullPath = drive.Path }
        };
    }

    internal static IEnumerable<DriveEntry> GetDrives()
    {
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (DriveInfo drive in drives)
            yield return CreateDriveEntry(drive);
    }

    private static DriveEntry GetDriveEntry(string path)
    {
        string normalizedPath = NormalizeDrivePath(path);
        try
        {
            return CreateDriveEntry(new DriveInfo(normalizedPath));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or DriveNotFoundException)
        {
            string title = FormatDriveTitle(normalizedPath, volumeLabel: null, TryGetShellDisplayName(normalizedPath));
            return new DriveEntry(normalizedPath, title, string.Empty);
        }
    }

    private static DriveEntry CreateDriveEntry(DriveInfo drive)
    {
        string path = NormalizeDrivePath(drive.Name);
        string? volumeLabel = null;
        string subtitle = string.Empty;

        try
        {
            if (drive.IsReady)
            {
                volumeLabel = drive.VolumeLabel;
                string freeSpace = ToReadableSize(drive.AvailableFreeSpace);
                string totalSpace = ToReadableSize(drive.TotalSize);
                subtitle = $"{freeSpace} free of {totalSpace}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DriveNotFoundException)
        {
        }

        string title = FormatDriveTitle(path, volumeLabel, TryGetShellDisplayName(path));
        return new DriveEntry(path, title, subtitle);
    }

    private static string NormalizeDrivePath(string path)
    {
        string upper = path.ToUpperInvariant();
        return upper.EndsWith(Path.DirectorySeparatorChar)
            ? upper
            : upper + Path.DirectorySeparatorChar;
    }

    private static string? TryGetShellDisplayName(string path)
    {
        try
        {
            return ShellHelper.GetDisplayName(path);
        }
        catch
        {
            return null;
        }
    }

    internal static string FormatDriveTitle(string drivePath, string? volumeLabel, string? shellDisplayName = null)
    {
        if (!string.IsNullOrWhiteSpace(shellDisplayName))
            return shellDisplayName;

        string normalizedPath = NormalizeDrivePath(drivePath);
        if (!string.IsNullOrWhiteSpace(volumeLabel))
        {
            string driveLetter = normalizedPath.TrimEnd(Path.DirectorySeparatorChar, Constants.UnixDirectorySeparator);
            return $"{volumeLabel} ({driveLetter})";
        }

        return normalizedPath;
    }

    internal static string ToReadableSize(long bytes)
    {
        int unitIndex = 0;
        double readableSize = bytes;

        while (readableSize >= 1024.0 && unitIndex < SizeUnits.Length - 1)
        {
            readableSize /= 1024.0;
            unitIndex++;
        }

        string unit = SizeUnits[unitIndex];
        return unitIndex == 0
            ? $"{bytes} {unit}"
            : $"{readableSize:F2} {unit}";
    }

    internal Result CreateOpenCurrentFolderResult(string path)
    {
        var folderPath = path.TrimEnd(Path.DirectorySeparatorChar);

        return new Result
        {
            Title = "Open in Default File Manager",
            SubTitle = "Use '>' to search subdirectories.",
            AutocompleteText = GetAutoCompleteText(path, ResultType.Folder),
            IconOrGlyph = folderPath,
            Score = 500,
            AddSelectedCount = false,
            CopyText = folderPath,
            Action = _ =>
            {
                OpenFolder(folderPath);
                return true;
            },
            ContextData = new SearchResult { Type = ResultType.Folder, FullPath = folderPath }
        };
    }

    internal Result CreateFileResult(string filePath, bool isRecursiveSearch, int score = 0, bool addSelectedCount = true)
    {
        var isShellLink = filePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
        var title = Path.GetFileName(filePath) ?? string.Empty;
        var directory = Path.GetDirectoryName(filePath) ?? string.Empty;
        string? shortcutTarget = isShellLink ? TryRetrieveShortcutTarget(filePath) : null;

        return new Result
        {
            Title = title,
            SubTitle =
                isRecursiveSearch ? filePath :
                isShellLink ? (shortcutTarget ?? string.Empty) :
                string.Empty,
            IconOrGlyph = filePath,
            AutocompleteText = GetAutoCompleteText(filePath, ResultType.File, shortcutTarget),
            Score = score,
            AddSelectedCount = addSelectedCount,
            CopyText = filePath,
            PreviewPanel = new Lazy<UserControl>(() => new PreviewPanel(_settings, _context, filePath, ResultType.File)),
            Action = _ =>
            {
                OpenFile(filePath, _settings.UseLocationAsWorkingDir ? directory : string.Empty);
                return true;
            },
            ToolTip = filePath,
            ContextData = new SearchResult { Type = ResultType.File, FullPath = filePath }
        };
    }

    internal void OpenFileAsAdmin(string filePath)
    {
        string directory = Path.GetDirectoryName(filePath) ?? string.Empty;
        OpenFile(filePath, _settings.UseLocationAsWorkingDir ? directory : string.Empty, asAdmin: true);
    }

    private void OpenFile(string filePath, string workingDir = "", bool asAdmin = false)
    {
        string verb = asAdmin ? "runas" : string.Empty;
        try
        {
            // useShellExecute is needed to open all types of files (e.g. .sln)
            ProcessHelper.StartProcess(
                filePath, workingDirectory: workingDir, useShellExecute: true, verb: verb);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            // User canceled UAC or shell prompt
        }
        catch (Exception e)
        {
            _context.Logger.LogError(e, $"Failed to open file {filePath}");
            _context.Notifications.ShowError("Could not open file");
        }
    }

    private void OpenFolder(string folderPath)
    {
        try
        {
            FileExplorerHelper.OpenFolder(folderPath);
        }
        catch (Exception e)
        {
            _context.Logger.LogError(e, $"Failed to open folder {folderPath}");
            _context.Notifications.ShowError("Could not open folder");
        }
    }
}

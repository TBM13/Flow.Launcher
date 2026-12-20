using System.IO;
using System.Windows;
using System.Windows.Controls;
using Flow.Launcher.Interop.Files;
using Flow.Launcher.Interop.Programs;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.Plugin.Explorer.Views;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Plugin.Explorer.Search;

public class ResultManager(Settings settings, PluginInitContext context)
{
    private static readonly string[] SizeUnits = ["B", "KB", "MB", "GB", "TB"];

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
                CreateFolderResult(Path.GetFileName(result.FullPath), isRecursive ? result.FullPath : string.Empty, result.FullPath, result.Score, addSelectedCount),
            ResultType.File =>
                CreateFileResult(result.FullPath, isRecursive, result.Score, addSelectedCount),
            _ => throw new ArgumentOutOfRangeException(null)
        };
    }

    internal static void ShowNativeContextMenu(string path, ResultType type, Point showPosition, bool showExtendedmenu)
    {
        System.Drawing.Point point = new((int)showPosition.X, (int)showPosition.Y);

        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            switch (type)
            {
                case ResultType.File:
                    var fileInfo = new FileInfo[] { new(path) };
                    ShellContextMenu.ShowContextMenu(fileInfo, point, showExtendedmenu);
                    break;

                case ResultType.Folder:
                    var folderInfo = new System.IO.DirectoryInfo[] { new(path) };
                    ShellContextMenu.ShowContextMenu(folderInfo, point, showExtendedmenu);
                    break;

                case ResultType.Volume:
                    var driveInfo = new DriveInfo[] { new(path) };
                    ShellContextMenu.ShowContextMenu(driveInfo, point, showExtendedmenu);
                    break;
            }
        });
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
    {
        string subtitle = string.Empty;
        try
        {
            var driveLetter = path[..1].ToUpperInvariant();
            DriveInfo drv = new(driveLetter);
            if (drv.IsReady)
            {
                var freespace = ToReadableSize(drv.AvailableFreeSpace);
                var totalspace = ToReadableSize(drv.TotalSize);
                subtitle = $"{freespace} free of {totalspace}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DriveNotFoundException)
        {
        }

        return new Result
        {
            Title = path.ToUpperInvariant(),
            SubTitle = subtitle,
            AutocompleteText = GetAutoCompleteText(path, ResultType.Volume),
            IconOrGlyph = path,
            Score = score,
            AddSelectedCount = false,
            Action = _ =>
            {
                OpenFolder(path);
                return true;
            },
            ToolTip = path,
            ContextData = new SearchResult { Type = ResultType.Volume, FullPath = path }
        };
    }

    internal static string ToReadableSize(long bytes)
    {
        int unitIndex = 0;
        double readableSize = bytes;

        while (readableSize > 1024.0 && unitIndex < SizeUnits.Length - 1)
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

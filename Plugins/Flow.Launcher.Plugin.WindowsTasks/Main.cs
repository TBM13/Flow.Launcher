using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;
using Microsoft.Win32.TaskScheduler;
using ScheduledTask = Microsoft.Win32.TaskScheduler.Task;
using Task = System.Threading.Tasks.Task;

namespace Flow.Launcher.Plugin.WindowsTasks;

internal static class WindowsTasksIcons
{
    private static readonly Lazy<ResourceDictionary> Dictionary = new(() =>
        (ResourceDictionary)Application.LoadComponent(
            new Uri("/Flow.Launcher.Plugin.WindowsTasks;component/Resources/Icons.xaml", UriKind.Relative)));

    public static readonly Lazy<ImageSource> Task = new(() => (ImageSource)Dictionary.Value["WindowsTasksIcon"]);
    public static readonly Lazy<ImageSource> TaskDisabled = new(() => (ImageSource)Dictionary.Value["WindowsTasksDisabledIcon"]);
}

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "239acbf0-8488-44ef-9a98-43025a3886ca",
        ActionKeywords = ["tsk"],
        Name = "Windows Tasks",
        Description = "Manage Windows tasks from Flow Launcher",
        Author = "TBM13",
        Version = "1.0.0",
        Icon = WindowsTasksIcons.Task,

        Plugin = new Main()
    };
}

public class Main : IPlugin, IContextMenu
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    internal readonly record struct ParsedTaskQuery(
        string FolderPath,
        string SearchTerm,
        bool IsBrowse,
        bool IsRecursive);

    internal sealed record TaskEntry(
        string Name,
        string Path,
        string FolderPath,
        bool Enabled,
        string LocalizedSubtitle);

    internal sealed record TaskFolderEntry(
        string Name,
        string Path,
        IReadOnlyList<TaskFolderEntry> SubFolders,
        IReadOnlyList<TaskEntry> Tasks);

    internal sealed record TaskSnapshot(
        TaskFolderEntry Root,
        Dictionary<string, TaskFolderEntry> FoldersByPath);

    private sealed record RawFolderData(
        string Name,
        string Path,
        List<string> ChildPaths,
        List<TaskEntry> Tasks);

    private readonly Lock _cacheLock = new();
    private TaskSnapshot? _cachedSnapshot;
    private long _cacheTimestampTick;
    private long _cacheGeneration;
    private Task<TaskSnapshot>? _refreshTask;

    private PluginInitContext _context = null!;
    private IStringMatcher _matcher = null!;

    public ValueTask InitAsync(PluginInitContext context)
    {
        _context = context;
        _matcher = context.StringMatcher;
        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        if (query.IsHomeQuery)
            yield break;

        // TODO: Support global searches
        // TODO: Figure out how to edit tasks since it requires admin privileges

        ParsedTaskQuery parsed = ParseQuery(query.Search);
        if (parsed.IsRecursive && string.IsNullOrWhiteSpace(parsed.SearchTerm))
            yield break;

        TaskSnapshot? snapshot = TryGetFreshSnapshot(query.IsReQuery);
        Action<string> navigate = q => _context.Launcher.ChangeQuery(q);
        if (snapshot is not null)
        {
            foreach (Result result in ExecuteQuery(parsed, snapshot, _matcher, token, query.ActionKeyword, navigate))
                yield return result;

            yield break;
        }

        Task<TaskSnapshot> refreshTask = GetOrStartRefreshTask(query.IsReQuery);

        if (!parsed.IsRecursive)
        {
            TaskFolderEntry? singleFolder = TryReadSingleFolder(parsed.FolderPath);
            if (singleFolder is null)
                yield break;

            IEnumerable<Result> singleResults = parsed.IsBrowse
                ? BrowseFolder(singleFolder, token, query.ActionKeyword, navigate)
                : MatchEntriesInFolder(singleFolder, parsed.SearchTerm, _matcher, isRecursive: false, token, query.ActionKeyword, navigate);

            foreach (Result result in singleResults)
                yield return result;

            yield break;
        }

        snapshot = await refreshTask.WaitAsync(token).ConfigureAwait(false);
        foreach (Result result in ExecuteQuery(parsed, snapshot, _matcher, token, query.ActionKeyword, navigate))
            yield return result;
    }

    internal static ParsedTaskQuery ParseQuery(string rawSearch)
    {
        string search = rawSearch.Replace('/', '\\');

        if (string.IsNullOrWhiteSpace(search))
            return new ParsedTaskQuery(string.Empty, string.Empty, IsBrowse: true, IsRecursive: false);

        int separatorIndex = search.LastIndexOf('\\');
        string folderPath = separatorIndex <= 0 ? string.Empty : search[..separatorIndex];
        string searchPart = separatorIndex == -1 ? search : search[(separatorIndex + 1)..];

        if (string.IsNullOrWhiteSpace(searchPart))
            return new ParsedTaskQuery(folderPath, string.Empty, IsBrowse: true, IsRecursive: false);

        string trimmedSearchPart = searchPart.TrimStart();
        if (trimmedSearchPart.StartsWith('>'))
            return new ParsedTaskQuery(folderPath, trimmedSearchPart[1..], IsBrowse: false, IsRecursive: true);

        return new ParsedTaskQuery(folderPath, searchPart, IsBrowse: false, IsRecursive: false);
    }

    internal static IEnumerable<Result> ExecuteQuery(
        ParsedTaskQuery parsed,
        TaskSnapshot snapshot,
        IStringMatcher matcher,
        CancellationToken token,
        string actionKeyword = "tsk",
        Action<string>? navigate = null)
    {
        TaskFolderEntry? targetFolder;
        if (string.IsNullOrEmpty(parsed.FolderPath))
        {
            targetFolder = snapshot.Root;
        }
        else
        {
            string normalizedPath = parsed.FolderPath.StartsWith('\\')
                ? parsed.FolderPath
                : "\\" + parsed.FolderPath;

            if (!snapshot.FoldersByPath.TryGetValue(normalizedPath, out targetFolder))
                yield break;
        }

        if (parsed.IsBrowse)
        {
            foreach (Result result in BrowseFolder(targetFolder, token, actionKeyword, navigate))
                yield return result;

            yield break;
        }

        if (parsed.IsRecursive)
        {
            if (string.IsNullOrWhiteSpace(parsed.SearchTerm))
                yield break;

            foreach (Result result in SearchRecursive(targetFolder, parsed.SearchTerm, matcher, token, actionKeyword, navigate))
                yield return result;

            yield break;
        }

        foreach (Result result in MatchEntriesInFolder(targetFolder, parsed.SearchTerm, matcher, isRecursive: false, token, actionKeyword, navigate))
            yield return result;
    }

    private static IEnumerable<Result> BrowseFolder(
        TaskFolderEntry folder,
        CancellationToken token,
        string actionKeyword,
        Action<string>? navigate)
    {
        foreach (TaskFolderEntry subFolder in folder.SubFolders)
        {
            token.ThrowIfCancellationRequested();
            yield return CreateResult(subFolder, isRecursive: false, score: 0, addSelectedCount: false, actionKeyword, navigate);
        }

        foreach (TaskEntry task in folder.Tasks)
        {
            token.ThrowIfCancellationRequested();
            yield return CreateResult(task, isRecursive: false, score: 0, addSelectedCount: false);
        }
    }

    private static IEnumerable<Result> SearchRecursive(
        TaskFolderEntry folder,
        string searchTerm,
        IStringMatcher matcher,
        CancellationToken token,
        string actionKeyword,
        Action<string>? navigate)
    {
        token.ThrowIfCancellationRequested();

        foreach (Result result in MatchEntriesInFolder(folder, searchTerm, matcher, isRecursive: true, token, actionKeyword, navigate))
            yield return result;

        foreach (TaskFolderEntry subFolder in folder.SubFolders)
        {
            token.ThrowIfCancellationRequested();

            foreach (Result childResult in SearchRecursive(subFolder, searchTerm, matcher, token, actionKeyword, navigate))
                yield return childResult;
        }
    }

    private static IEnumerable<Result> MatchEntriesInFolder(
        TaskFolderEntry folder,
        string searchTerm,
        IStringMatcher matcher,
        bool isRecursive,
        CancellationToken token,
        string actionKeyword,
        Action<string>? navigate)
    {
        foreach (TaskFolderEntry subFolder in folder.SubFolders)
        {
            token.ThrowIfCancellationRequested();

            MatchResult match = matcher.FuzzySearch(searchTerm, subFolder.Name);
            if (match.IsThresholdMet)
                yield return CreateResult(subFolder, isRecursive, match.Score, addSelectedCount: true, actionKeyword, navigate);
        }

        foreach (TaskEntry task in folder.Tasks)
        {
            token.ThrowIfCancellationRequested();

            MatchResult match = matcher.FuzzySearch(searchTerm, task.Name);
            if (match.IsThresholdMet)
                yield return CreateResult(task, isRecursive, match.Score, addSelectedCount: true);
        }
    }

    private void InvalidateCache()
    {
        lock (_cacheLock)
        {
            _cachedSnapshot = null;
            _cacheTimestampTick = 0;
            _refreshTask = null;
            _cacheGeneration++;
        }
    }

    private TaskSnapshot? TryGetFreshSnapshot(bool forceRefresh)
    {
        if (forceRefresh)
            return null;

        lock (_cacheLock)
        {
            if (_cachedSnapshot is not null
                && Environment.TickCount64 - _cacheTimestampTick < (long)CacheTtl.TotalMilliseconds)
            {
                return _cachedSnapshot;
            }

            return null;
        }
    }

    private Task<TaskSnapshot> GetOrStartRefreshTask(bool forceRefresh)
    {
        lock (_cacheLock)
        {
            if (!forceRefresh
                && _cachedSnapshot is not null
                && Environment.TickCount64 - _cacheTimestampTick < (long)CacheTtl.TotalMilliseconds)
            {
                return Task.FromResult(_cachedSnapshot);
            }

            if (!forceRefresh && _refreshTask is not null)
                return _refreshTask;

            if (forceRefresh)
            {
                _cachedSnapshot = null;
                _cacheTimestampTick = 0;
                _cacheGeneration++;
            }

            long generation = _cacheGeneration;
            Task<TaskSnapshot> task = Task.Run(() => BuildSnapshotAndStore(generation));
            _refreshTask = task;
            return task;
        }
    }

    private TaskSnapshot BuildSnapshotAndStore(long generation)
    {
        try
        {
            TaskSnapshot snapshot = BuildSnapshot();
            lock (_cacheLock)
            {
                if (_cacheGeneration == generation)
                {
                    _cachedSnapshot = snapshot;
                    _cacheTimestampTick = Environment.TickCount64;
                    _refreshTask = null;
                }
            }

            return snapshot;
        }
        catch
        {
            lock (_cacheLock)
            {
                if (_cacheGeneration == generation)
                    _refreshTask = null;
            }

            throw;
        }
    }

    internal static TaskSnapshot BuildSnapshot()
    {
        ConcurrentDictionary<string, RawFolderData> rawByPath = new(StringComparer.OrdinalIgnoreCase);
        List<string> workItems = [];

        RawFolderData rootRaw;
        using (TaskService seedService = new())
        {
            using TaskFolder root = seedService.RootFolder;
            rootRaw = ReadFolderDirect(root);
            rawByPath[rootRaw.Path] = rootRaw;

            foreach (string path1 in rootRaw.ChildPaths)
            {
                using TaskFolder? folder1 = TryGetFolder(seedService, path1);
                if (folder1 is null)
                    continue;

                RawFolderData raw1 = ReadFolderDirect(folder1);
                rawByPath[raw1.Path] = raw1;

                foreach (string path2 in raw1.ChildPaths)
                {
                    using TaskFolder? folder2 = TryGetFolder(seedService, path2);
                    if (folder2 is null)
                        continue;

                    RawFolderData raw2 = ReadFolderDirect(folder2);
                    rawByPath[raw2.Path] = raw2;
                    workItems.AddRange(raw2.ChildPaths);
                }
            }
        }

        if (workItems.Count > 0)
        {
            Parallel.ForEach(
                workItems,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) },
                static () => new TaskService(),
                (startPath, _, workerService) =>
                {
                    Stack<string> stack = new();
                    stack.Push(startPath);

                    while (stack.Count > 0)
                    {
                        string currentPath = stack.Pop();
                        using TaskFolder? folder = TryGetFolder(workerService, currentPath);
                        if (folder is null)
                            continue;

                        RawFolderData raw = ReadFolderDirect(folder);
                        rawByPath[raw.Path] = raw;

                        foreach (string childPath in raw.ChildPaths)
                            stack.Push(childPath);
                    }

                    return workerService;
                },
                static workerService => workerService.Dispose());
        }

        Dictionary<string, TaskFolderEntry> foldersByPath = new(rawByPath.Count, StringComparer.OrdinalIgnoreCase);
        TaskFolderEntry rootEntry = AssembleFolder(rootRaw.Path, rawByPath, foldersByPath)
            ?? new TaskFolderEntry(rootRaw.Name, rootRaw.Path, [], rootRaw.Tasks);

        foldersByPath.TryAdd(rootEntry.Path, rootEntry);
        return new TaskSnapshot(rootEntry, foldersByPath);
    }

    private static TaskFolderEntry? AssembleFolder(
        string path,
        ConcurrentDictionary<string, RawFolderData> rawByPath,
        Dictionary<string, TaskFolderEntry> foldersByPath)
    {
        if (!rawByPath.TryGetValue(path, out RawFolderData? raw))
            return null;

        List<TaskFolderEntry> subFolders = new(raw.ChildPaths.Count);
        foreach (string childPath in raw.ChildPaths)
        {
            if (AssembleFolder(childPath, rawByPath, foldersByPath) is { } childEntry)
                subFolders.Add(childEntry);
        }

        TaskFolderEntry entry = new(raw.Name, raw.Path, subFolders, raw.Tasks);
        foldersByPath[entry.Path] = entry;
        return entry;
    }

    private static TaskFolderEntry? TryReadSingleFolder(string folderPath)
    {
        using TaskService service = new();
        TaskFolder? folder;

        if (string.IsNullOrEmpty(folderPath))
        {
            folder = service.RootFolder;
        }
        else
        {
            string normalizedPath = folderPath.StartsWith('\\') ? folderPath : "\\" + folderPath;
            folder = TryGetFolder(service, normalizedPath);
        }

        if (folder is null)
            return null;

        using (folder)
        {
            string path = folder.Path;
            string name = folder.Name;
            List<TaskFolderEntry> subFolders = [];

            try
            {
                foreach (TaskFolder subFolder in folder.SubFolders)
                {
                    using (subFolder)
                    {
                        subFolders.Add(new TaskFolderEntry(subFolder.Name, subFolder.Path, [], []));
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or COMException)
            {
            }

            List<TaskEntry> tasks = ReadTasksInFolder(folder, path);
            return new TaskFolderEntry(name, path, subFolders, tasks);
        }
    }

    private static RawFolderData ReadFolderDirect(TaskFolder folder)
    {
        string folderPath = folder.Path;
        string folderName = folder.Name;
        List<string> childPaths = [];

        try
        {
            foreach (TaskFolder subFolder in folder.SubFolders)
            {
                using (subFolder)
                {
                    childPaths.Add(subFolder.Path);
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or COMException)
        {
        }

        List<TaskEntry> tasks = ReadTasksInFolder(folder, folderPath);
        return new RawFolderData(folderName, folderPath, childPaths, tasks);
    }

    private static List<TaskEntry> ReadTasksInFolder(TaskFolder folder, string folderPath)
    {
        List<TaskEntry> tasks = [];

        try
        {
            foreach (ScheduledTask task in folder.Tasks)
            {
                using (task)
                {
                    tasks.Add(ReadTaskEntry(task, folderPath));
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or COMException)
        {
        }

        return tasks;
    }

    private static TaskEntry ReadTaskEntry(ScheduledTask task, string folderPath)
    {
        string name = task.Name;
        string path = task.Path;
        bool enabled = false;
        TaskState state = TaskState.Unknown;
        DateTime lastRunTime = DateTime.MinValue;
        DateTime nextRunTime = DateTime.MinValue;

        try
        {
            enabled = task.Enabled;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or COMException)
        {
        }

        try
        {
            state = task.State;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or COMException)
        {
        }

        try
        {
            lastRunTime = task.LastRunTime;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or COMException)
        {
        }

        if (enabled)
        {
            try
            {
                nextRunTime = task.NextRunTime;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or COMException)
            {
            }
        }

        string subtitle = FormatLocalizedSubtitle(state, enabled, lastRunTime, nextRunTime);
        return new TaskEntry(name, path, folderPath, enabled, subtitle);
    }

    private static TaskFolder? TryGetFolder(TaskService service, string folderPath)
    {
        try
        {
            return service.GetFolder(folderPath);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException or COMException)
        {
            return null;
        }
    }

    public async IAsyncEnumerable<Result> LoadContextMenusAsync(
        Result selectedResult,
        ActionContext context,
        [EnumeratorCancellation] CancellationToken token = default)
    {
        if (selectedResult.ContextData is TaskEntry task)
        {
            if (task.Enabled)
            {
                yield return new Result
                {
                    Title = "Disable",
                    IconOrGlyph = "\xEB4A",
                    AsyncAction = _ => SetTaskEnabledAsync(task.Path, enabled: false)
                };
            }
            else
            {
                yield return new Result
                {
                    Title = "Enable",
                    IconOrGlyph = "\xEB49",
                    AsyncAction = _ => SetTaskEnabledAsync(task.Path, enabled: true)
                };
            }
        }
    }

    private static Result CreateResult(
        TaskFolderEntry folder,
        bool isRecursive,
        int score,
        bool addSelectedCount,
        string actionKeyword,
        Action<string>? navigate)
    {
        string autocomplete = folder.Path.EndsWith('\\') ? folder.Path : folder.Path + '\\';
        string navigateQuery = string.IsNullOrEmpty(actionKeyword)
            ? autocomplete
            : $"{actionKeyword} {autocomplete}";
        return new Result
        {
            Title = folder.Name,
            SubTitle = isRecursive ? folder.Path : string.Empty,
            AutocompleteText = (true, autocomplete),
            IconOrGlyph = "\uF12B",
            ContextData = folder,
            CopyText = folder.Path,
            ToolTip = folder.Path,
            Score = score,
            AddSelectedCount = addSelectedCount,
            Action = navigate is null
                ? null
                : _ =>
                {
                    navigate(navigateQuery);
                    return false;
                }
        };
    }

    private static Result CreateResult(TaskEntry task, bool isRecursive, int score, bool addSelectedCount)
    {
        return new Result
        {
            Title = task.Name,
            SubTitle = isRecursive ? task.Path : task.LocalizedSubtitle,
            AutocompleteText = (true, task.Path),
            Icon = task.Enabled ? WindowsTasksIcons.Task.Value : WindowsTasksIcons.TaskDisabled.Value,
            ContextData = task,
            CopyText = task.Path,
            ToolTip = $"{task.Path}\n\n{task.LocalizedSubtitle}",
            Score = score,
            AddSelectedCount = addSelectedCount
        };
    }

    private async ValueTask<bool> SetTaskEnabledAsync(string taskPath, bool enabled)
    {
        string actionName = enabled ? "enable" : "disable";
        try
        {
            Interop.Programs.ElevatedProcessResult result = await Interop.Programs.ProcessHelper.TryRunElevatedAsync(
                Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
                ["/Change", "/TN", taskPath, enabled ? "/Enable" : "/Disable"]).ConfigureAwait(false);

            if (result.CancelledByUser)
                return false;

            if (result.ExitCode != 0)
            {
                _context.Logger.LogError($"schtasks exited with code {result.ExitCode} while trying to {actionName} task '{taskPath}'");
                _context.Notifications.ShowError($"Failed to {actionName} task", $"schtasks returned exit code {result.ExitCode}.");
                return false;
            }
        }
        catch (Exception ex)
        {
            _context.Logger.LogError(ex, $"Failed to {actionName} task '{taskPath}'");
            _context.Notifications.ShowError($"Failed to {actionName} task", ex.Message);
            return false;
        }

        InvalidateCache();
        _context.Launcher.ReQuery();
        return true;
    }

    private static string FormatLocalizedSubtitle(
        TaskState state,
        bool enabled,
        DateTime lastRunTime,
        DateTime nextRunTime)
    {
        StringBuilder sb = new();
        string localizedState = state switch
        {
            TaskState.Disabled => "Disabled",
            TaskState.Queued => "Queued",
            TaskState.Ready => "Ready",
            TaskState.Running => "Running",
            TaskState.Unknown or _ => "Unknown",
        };
        sb.Append($"State: {localizedState}");

        // A 1999 date usually means the task was never run
        if (lastRunTime.Year >= 2000)
        {
            sb.Append(" - ");

            string lastRunFormatted = lastRunTime.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.CurrentCulture);
            sb.Append($"Last run: {lastRunFormatted}");
        }

        // A 0001 date usually means there is no next run time scheduled
        if (nextRunTime.Year != 1 && enabled)
        {
            sb.Append(" - ");

            string nextRunFormatted = nextRunTime.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.CurrentCulture);
            sb.Append($"Next run: {nextRunFormatted}");
        }

        return sb.ToString();
    }
}

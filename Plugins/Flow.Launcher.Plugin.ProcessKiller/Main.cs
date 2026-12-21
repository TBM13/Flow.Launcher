using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Flow.Launcher.Plugin.ProcessKiller.Settings;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;

namespace Flow.Launcher.Plugin.ProcessKiller;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "b64d0a79-329a-48b0-b53f-d658318a1bf6",
        ActionKeywords = ["kill"],
        Name = "Process Killer",
        Description = "Kill running processes from Flow",
        Author = "Flow-Launcher",
        Version = "1.0.0",
        Icon = new(() =>
        {
            ResourceDictionary dict = (ResourceDictionary)Application.LoadComponent(
                new Uri("/Flow.Launcher.Plugin.ProcessKiller;component/Resources/Icons.xaml", UriKind.Relative));
            return (ImageSource)dict["ProcessKillerIcon"];
        }),

        Plugin = new Main()
    };
}

public class Main : IPlugin, IContextMenu, ISettingProvider
{
    private PluginInitContext _context = null!;
    private Settings.Settings _settings = null!;
    private SettingsViewModel _viewModel = null!;

    public ValueTask InitAsync(PluginInitContext context)
    {
        _context = context;
        _settings = context.Storage.LoadSettings<Settings.Settings>();
        _viewModel = new SettingsViewModel(_settings);
        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        // We do not participate on the home query
        if (query.IsHomeQuery)
            yield break;

        List<ProcessInfo>? killableProcesses = ProcessUtils.GetKillableProcesses(_settings, _context.Logger, forceRefresh: query.IsReQuery);
        if (killableProcesses is null)
            yield break;

        foreach (Result result in ExecuteQuery(query, killableProcesses, token))
            yield return result;
    }

    internal IEnumerable<Result> ExecuteQuery(
        Query query,
        IReadOnlyList<ProcessInfo> killableProcesses,
        CancellationToken token = default)
    {
        if (query.IsHomeQuery)
            yield break;

        string searchTerm = query.Search;
        bool hasSearchTerm = !string.IsNullOrWhiteSpace(searchTerm);
        int matchedCount = 0;
        Result? firstResult = null;
        bool allSamePath = true;

        foreach (ProcessInfo pr in killableProcesses)
        {
            token.ThrowIfCancellationRequested();

            string processNameIdTitle = $"{pr.ProcessName} - {pr.Pid}";

            int score = 0;
            if (hasSearchTerm)
            {
                MatchResult match = _context.StringMatcher.FuzzySearchBest(
                    searchTerm, pr.WindowTitle, pr.Path, processNameIdTitle);

                if (!match.IsThresholdMet)
                    continue;

                score = match.Score;
            }

            // Add score to prioritize processes with visible windows
            if (_settings.PutVisibleWindowProcessesTop && pr.AnyWindowVisible)
                score += 200;

            int pid = pr.Pid;
            string processName = pr.ProcessName;
            Result result = new()
            {
                IconOrGlyph = pr.Path,
                Title = _settings.ShowWindowTitle && pr.WindowTitle is not null
                    ? pr.WindowTitle : processNameIdTitle,
                ToolTip = $"{processNameIdTitle}\n\n{pr.Path}",
                SubTitle = pr.Path,
                Score = score,
                AddSelectedCount = hasSearchTerm,
                ContextData = pr.Path,
                AutocompleteText = (true, processName),
                AsyncAction = async _ =>
                {
                    await Task.Run(() => ProcessUtils.TryKill(pid, processName, _context)).ConfigureAwait(false);
                    ProcessUtils.InvalidateCache();
                    // Re-query to refresh process list
                    _context.Launcher.ReQuery();
                    return true;
                }
            };

            if (firstResult is null)
                firstResult = result;
            else if (allSamePath && !string.Equals(firstResult.SubTitle, result.SubTitle, StringComparison.OrdinalIgnoreCase))
                allSamePath = false;

            matchedCount++;
            yield return result;
        }

        // If all results have the same process path and they are ALL the instances
        // of that process, add a result to kill all of them at once
        if (matchedCount > 1 && hasSearchTerm && allSamePath && firstResult is not null)
        {
            List<ProcessInfo> processesWithSamePath =
                [.. killableProcesses.Where(
                    pr => pr.Path.Equals(firstResult.SubTitle, StringComparison.OrdinalIgnoreCase))];

            if (processesWithSamePath.Count == matchedCount)
            {
                string processName = processesWithSamePath[0].ProcessName;
                yield return new Result
                {
                    IconOrGlyph = firstResult.IconOrGlyph,
                    Title = $"Kill all instances of \"{processName}\"",
                    SubTitle = $"Kill {processesWithSamePath.Count} processes",
                    Score = 2000,
                    AsyncAction = async _ =>
                    {
                        await Task.Run(() =>
                        {
                            foreach (ProcessInfo p in processesWithSamePath)
                                ProcessUtils.TryKill(p.Pid, p.ProcessName, _context);
                        }).ConfigureAwait(false);

                        ProcessUtils.InvalidateCache();
                        // Re-query to refresh process list
                        _context.Launcher.ReQuery();
                        return true;
                    }
                };
            }
        }
    }

    public async IAsyncEnumerable<Result> LoadContextMenusAsync(
        Result selectedResult,
        ActionContext context,
        [EnumeratorCancellation] CancellationToken token = default)
    {
        if (selectedResult.ContextData is not string processPath)
            yield break;

        // get all non-system processes whose file path matches that of the given result (processPath)
        List<(int Pid, string ProcessName)> processes = ProcessUtils.GetProcessesWithPath(processPath, _context.Logger);
        if (processes.Count == 0)
            yield break;

        yield return new Result
        {
            Title = $"Kill all instances ({processes.Count})",
            SubTitle = $"Kill all instances of {processPath}",
            AsyncAction = async _ =>
            {
                await Task.Run(() =>
                {
                    foreach (var (pid, name) in processes)
                        ProcessUtils.TryKill(pid, name, _context);
                }).ConfigureAwait(false);

                ProcessUtils.InvalidateCache();
                _context.Launcher.ReQuery();
                return true;
            },
            IconOrGlyph = processPath
        };
    }

    public Control CreateSettingPanel()
    {
        return new SettingsControl(_viewModel);
    }
}

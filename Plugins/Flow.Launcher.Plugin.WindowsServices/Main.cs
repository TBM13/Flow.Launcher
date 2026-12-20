using System.Runtime.CompilerServices;
using System.Windows.Controls;
using Flow.Launcher.Interop.Services;
using Flow.Launcher.Plugin.WindowsServices.Preview;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;

namespace Flow.Launcher.Plugin.WindowsServices;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "42f63e8d-3d3d-4b4b-9e91-c6094bf240ec",
        ActionKeywords = ["svc"],
        Name = "Windows Services",
        Description = "Manage Windows services.",
        Author = "TBM13",
        Version = "2.0.0",
        IcoPath = "Images/Plugin.WindowsServices.png",

        Plugin = new Main()
    };
}

public sealed class Main : IPlugin, IContextMenu
{
    private const string RunningOverlayIcon = "Images/Plugin.WindowsServices.Running.png";

    private PluginInitContext _context = null!;
    private IStringMatcher _matcher = null!;
    private readonly ServiceManager _serviceManager = new();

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

        bool isGlobalQuery = query.ActionKeyword.Length == 0;
        if (isGlobalQuery && string.IsNullOrWhiteSpace(query.Search))
            yield break;

        ServicesSnapshot snapshot;
        try
        {
            snapshot = _serviceManager.GetServicesSnapshot(forceRefresh: query.IsReQuery);
        }
        catch (Exception ex)
        {
            _context.Logger.LogError(ex, $"Failed to enumerate Windows services");
            _context.Notifications.ShowError("Failed to enumerate Windows services", ex.Message);
            yield break;
        }

        foreach (Result result in ExecuteQuery(query, snapshot, _matcher, token))
            yield return result;
    }

    internal IEnumerable<Result> ExecuteQuery(
        Query query,
        ServicesSnapshot snapshot,
        IStringMatcher matcher,
        CancellationToken token = default)
    {
        if (query.IsHomeQuery)
            yield break;

        bool isGlobalQuery = query.ActionKeyword.Length == 0;
        if (isGlobalQuery && string.IsNullOrWhiteSpace(query.Search))
            yield break;

        string search = query.Search.Trim();
        bool isSearch = search.Length > 0;
        bool hasPidQuery = uint.TryParse(search, out uint pidQuery) && pidQuery > 0;

        if (!isSearch)
        {
            List<ServiceInfo> sorted = [.. snapshot.Services];
            sorted.Sort(static (a, b) =>
                StringComparer.CurrentCultureIgnoreCase.Compare(a.DisplayName, b.DisplayName));

            foreach (ServiceInfo svc in sorted)
            {
                token.ThrowIfCancellationRequested();
                yield return CreateServiceResult(svc, snapshot.DisplayNameMap, query.ActionKeyword, score: 0, addSelectedCount: false);
            }

            yield break;
        }

        foreach (ServiceInfo svc in snapshot.Services)
        {
            token.ThrowIfCancellationRequested();

            int score = 0;
            bool matched = false;

            if (hasPidQuery && svc.ProcessId == pidQuery)
            {
                score = 2500;
                matched = true;
            }
            else if (svc.ServiceName.Equals(search, StringComparison.OrdinalIgnoreCase))
            {
                score = 2200;
                matched = true;
            }
            else
            {
                MatchResult nameMatch = matcher.FuzzySearchBest(search, svc.DisplayName, svc.ServiceName);
                if (nameMatch.IsThresholdMet)
                {
                    score = nameMatch.Score + 1000;
                    matched = true;
                }
                else
                {
                    MatchResult metaMatch = matcher.FuzzySearchBest(search, svc.FormattedState, svc.FormattedStartType);
                    if (metaMatch.IsThresholdMet)
                    {
                        score = metaMatch.Score;
                        matched = true;
                    }
                }
            }

            if (matched)
                yield return CreateServiceResult(svc, snapshot.DisplayNameMap, query.ActionKeyword, score, addSelectedCount: true);
        }
    }

    public async IAsyncEnumerable<Result> LoadContextMenusAsync(
        Result selectedResult,
        ActionContext context,
        [EnumeratorCancellation] CancellationToken token = default)
    {
        if (selectedResult.ContextData is not ServiceInfo svc)
            yield break;

        // Lifecycle actions
        if (svc.IsRunning)
        {
            if (svc.CanStop && !svc.IsDisabled)
                yield return CreateActionMenuItem("Restart", "Stop and start the service", "\uE777", svc, ServiceAction.Restart);

            if (svc.CanStop)
                yield return CreateActionMenuItem("Stop", "Stop the running service", "\uE71A", svc, ServiceAction.Stop);

            if (svc.CanPauseAndContinue)
                yield return CreateActionMenuItem("Pause", "Pause the running service", "\uE769", svc, ServiceAction.Pause);
        }
        else if (svc.IsPaused)
        {
            if (svc.CanPauseAndContinue)
                yield return CreateActionMenuItem("Resume", "Resume the paused service", "\uE768", svc, ServiceAction.Continue);

            if (svc.CanStop && !svc.IsDisabled)
                yield return CreateActionMenuItem("Restart", "Stop and start the service", "\uE777", svc, ServiceAction.Restart);

            if (svc.CanStop)
                yield return CreateActionMenuItem("Stop", "Stop the paused service", "\uE71A", svc, ServiceAction.Stop);
        }
        else if (svc.IsStopped && !svc.IsDisabled)
        {
            yield return CreateActionMenuItem("Start", "Start the service", "\uE768", svc, ServiceAction.Start);
        }

        // Startup type actions
        if (svc.IsDisabled)
        {
            bool willStart = !svc.IsActive;
            yield return CreateActionMenuItem(
                "Enable (Automatic)",
                willStart ? "Set startup type to Automatic & start the service" : "Set startup type to Automatic",
                "\uEB49",
                svc,
                willStart ? ServiceAction.EnableAndStartAutomatic : ServiceAction.SetAutomatic);

            yield return CreateActionMenuItem(
                "Enable (Automatic Delayed)",
                willStart ? "Set startup type to Automatic (Delayed Start) & start the service" : "Set startup type to Automatic (Delayed Start)",
                "\uEB49",
                svc,
                willStart ? ServiceAction.EnableAndStartAutomaticDelayed : ServiceAction.SetAutomaticDelayed);

            yield return CreateActionMenuItem(
                "Enable (Manual)",
                willStart ? "Set startup type to Manual & start the service" : "Set startup type to Manual",
                "\uEB49",
                svc,
                willStart ? ServiceAction.EnableAndStartManual : ServiceAction.SetManual);
        }
        else
        {
            bool willStop = svc.IsActive && svc.CanStop;
            yield return CreateActionMenuItem(
                "Disable",
                willStop ? "Set startup type to Disabled & stop the service" : "Set startup type to Disabled",
                "\uEB4A",
                svc,
                willStop ? ServiceAction.DisableAndStop : ServiceAction.SetDisabled);
        }
    }

    private Result CreateServiceResult(
        ServiceInfo svc,
        IReadOnlyDictionary<string, string> displayNameMap,
        string actionKeyword,
        int score,
        bool addSelectedCount)
    {
        return new Result
        {
            Title = svc.DisplayName,
            SubTitle = GetResultSubTitle(svc),
            IconOrGlyph = svc.IconPath ?? PluginMetadataDefinition.Metadata.IcoPath,
            OverlayImagePath = svc.IsRunning ? RunningOverlayIcon : null,
            AutocompleteText = (true, svc.ServiceName),
            CopyText = svc.ServiceName,
            RecordKey = svc.ServiceName,
            ContextData = svc,
            Score = score,
            AddSelectedCount = addSelectedCount,
            Action = _ =>
            {
                _context.Clipboard.Copy(svc.ServiceName);
                return true;
            },
            PreviewPanel = new Lazy<UserControl>(() => new PreviewPanel(
                svc,
                displayNameMap,
                actionKeyword,
                ExecuteServiceActionAsync,
                _context.Clipboard,
                _context.Launcher))
        };
    }

    private Result CreateActionMenuItem(
        string title,
        string subTitle,
        string glyph,
        ServiceInfo svc,
        ServiceAction action)
    {
        return new Result
        {
            Title = title,
            SubTitle = subTitle,
            IconOrGlyph = glyph,
            AsyncAction = async _ =>
            {
                await ExecuteServiceActionAsync(svc, action);
                return false;
            }
        };
    }

    private async Task<bool> ExecuteServiceActionAsync(ServiceInfo service, ServiceAction action)
    {
        ServiceActionResult result = await _serviceManager.ExecuteActionAsync(service, action);
        if (result.Succeeded)
        {
            _context.Launcher.ReQuery(reselect: false);
            return true;
        }

        if (!result.Cancelled)
        {
            _context.Logger.LogError($"Service action {action} failed for '{service.ServiceName}': {result.ErrorMessage}");
            _context.Notifications.ShowError(
                $"Failed to {FormatActionVerb(action)} '{service.DisplayName}'",
                result.ErrorMessage ?? "Unknown error");
        }

        return false;
    }

    private static string GetResultSubTitle(ServiceInfo svc)
    {
        string statePart = svc.IsRunning && svc.ProcessId > 0
            ? $"{svc.FormattedState} (PID {svc.ProcessId})"
            : svc.FormattedState;

        return $"{statePart}  •  {svc.FormattedStartType}  •  {svc.ServiceName}";
    }

    private static string FormatActionVerb(ServiceAction action) => action switch
    {
        ServiceAction.Start => "start",
        ServiceAction.Stop => "stop",
        ServiceAction.Restart => "restart",
        ServiceAction.Pause => "pause",
        ServiceAction.Continue => "resume",
        ServiceAction.DisableAndStop or ServiceAction.SetDisabled => "disable",
        ServiceAction.EnableAndStartAutomatic or ServiceAction.EnableAndStartAutomaticDelayed
            or ServiceAction.EnableAndStartManual => "enable",
        _ => "configure"
    };
}

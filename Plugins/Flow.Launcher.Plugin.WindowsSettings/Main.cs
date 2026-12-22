using System.Runtime.CompilerServices;
using Flow.Launcher.Plugin.WindowsSettings.Settings;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;

namespace Flow.Launcher.Plugin.WindowsSettings;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "5b1ac9a65f5a4717980d1b2a743b9855",
        ActionKeywords = ["cfg"],
        GlobalQueryEnabled = true,
        Name = "Windows Settings",
        Description = "List and search Windows 11 settings.",
        Author = "TBM13",
        Version = "1.0.0",
        IcoPath = Const.WindowsSettingsIcon,
        Plugin = new Main()
    };
}

public sealed class Main : IPlugin
{
    private PluginInitContext _context = null!;
    private IStringMatcher _matcher = null!;

    /// <summary>
    /// Key is a page's path (e.g. "System/Display/").
    /// Value is all the settings that should be shown on that path.
    /// </summary>
    private readonly Dictionary<string, List<SettingEntry>> _allSettings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SettingEntry[]> _recursiveSettings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The settings shown for an empty or home query.
    /// </summary>
    private List<Result> _rootSettings = [];
    private SettingEntry[] _flatSettings = [];

    public ValueTask InitAsync(PluginInitContext ctx)
    {
        _context = ctx;
        _matcher = ctx.StringMatcher;

        AddPage(string.Empty, AllSettings.Settings);
        _rootSettings = [.. _allSettings[AllSettings.Settings.LocalPath].Select(e => e.Result)];
        _flatSettings = [.. _allSettings.Values.SelectMany(static list => list)];
        BuildRecursiveSettings();
        return ValueTask.CompletedTask;
    }

    private void BuildRecursiveSettings()
    {
        foreach (string path in _allSettings.Keys)
        {
            if (path.Length == 0)
                continue;

            _recursiveSettings[path] =
            [
                .. _allSettings
                    .Where(kv => kv.Key.StartsWith(path, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(static kv => kv.Value)
            ];
        }
    }

    private void AddPage(string path, SettingsPage page)
    {
        AddSetting(path, page);
        path += page.LocalPath;

        foreach (Setting setting in page.Settings)
        {
            if (setting is SettingsPage subPage)
                AddPage(path, subPage);
            else
                AddSetting(path, setting);
        }
    }

    private void AddSetting(string path, Setting setting)
    {
        Result result = setting.ToResult(_context);
        result.SubTitle = path.TrimEnd('/').Replace("/", "  ˃  ");

        if (setting is SettingsPage page)
            result.AutocompleteText = (true, path + page.LocalPath);

        SettingEntry entry = new(result, [setting.Name, .. setting.AlternativeNames]);
        if (!_allSettings.TryGetValue(path, out List<SettingEntry>? pathSettings))
        {
            pathSettings = [];
            _allSettings[path] = pathSettings;
        }

        pathSettings.Add(entry);
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        // On empty action-keyword queries, show all the root setting pages
        if (query.ActionKeyword.Length > 0 && string.IsNullOrWhiteSpace(query.Search))
        {
            foreach (Result root in _rootSettings)
            {
                token.ThrowIfCancellationRequested();
                yield return root;
            }
            yield break;
        }

        IReadOnlyList<SettingEntry>? settingsToSearch = null;
        string? normalized = null;
        int matchedPathLength = 0;
        string searchString = query.Search;

        // If the query has a valid path, remove it and limit the search to that path's settings
        int lastSeparatorIndex = searchString.LastIndexOfAny('/', '\\');
        if (lastSeparatorIndex != -1)
        {
            string candidate = searchString.Contains('\\')
                ? searchString.Replace('\\', '/')
                : searchString;
            ReadOnlySpan<char> pathSpan = candidate.AsSpan(0, lastSeparatorIndex + 1);
            var lookup = _allSettings.GetAlternateLookup<ReadOnlySpan<char>>();
            if (lookup.TryGetValue(pathSpan, out List<SettingEntry>? pathSettings))
            {
                normalized = candidate;
                matchedPathLength = lastSeparatorIndex + 1;
                settingsToSearch = pathSettings;
                // Remove the path, leave only the search term
                searchString = candidate[matchedPathLength..];
            }
            else
            {
                // Explicit path prefix does not match any settings page
                yield break;
            }
        }

        string trimmedSearch = searchString.TrimStart();
        if (trimmedSearch.StartsWith('>'))
        {
            searchString = trimmedSearch[1..];
            if (string.IsNullOrWhiteSpace(searchString))
                yield break;

            if (normalized is not null)
            {
                var recursiveLookup = _recursiveSettings.GetAlternateLookup<ReadOnlySpan<char>>();
                settingsToSearch = recursiveLookup[normalized.AsSpan(0, matchedPathLength)];
            }
            else
            {
                settingsToSearch = _flatSettings;
            }
        }
        else
        {
            settingsToSearch ??= _flatSettings;
        }

        // If the query does not have a search term, return all the settings for this path
        if (string.IsNullOrWhiteSpace(searchString))
        {
            foreach (SettingEntry entry in settingsToSearch)
            {
                token.ThrowIfCancellationRequested();
                yield return entry.Result;
            }
            yield break;
        }

        // Query has a search term: only return settings that match
        foreach (SettingEntry entry in settingsToSearch)
        {
            token.ThrowIfCancellationRequested();

            MatchResult match = _matcher.FuzzySearchBest(searchString, entry.SearchNames);
            if (match.IsThresholdMet)
                yield return entry.Result with { Score = match.Score, AddSelectedCount = true };
        }
    }

    /// <param name="SearchNames">The searchable names of a setting: its display name and all its alternative names.</param>
    private sealed record SettingEntry(Result Result, string[] SearchNames);
}

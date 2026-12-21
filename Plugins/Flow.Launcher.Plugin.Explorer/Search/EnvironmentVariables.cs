using System.Collections;
using System.IO;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Plugin.Explorer.Search;

public static class EnvironmentVariables
{
    private static readonly Lazy<SortedDictionary<string, string>> EnvStringPathsLazy = new(LoadEnvironmentStringPaths);

    private static SortedDictionary<string, string> EnvStringPaths => EnvStringPathsLazy.Value;

    internal static bool IsEnvironmentVariableSearch(ReadOnlySpan<char> search)
    {
        return search.StartsWith('%')
                && !search.SequenceEqual("%%")
                && !search.ContainsAny('\\', '/')
                && EnvStringPaths.Count > 0;
    }

    public static bool HasEnvironmentVar(string search)
    {
        // Fast reject: most queries don't contain '%'
        if (string.IsNullOrEmpty(search) || !search.Contains('%'))
            return false;

        // "c:\foo %appdata%\" returns false
        ReadOnlySpan<char> remaining = search;

        while (true)
        {
            int sepIdx = remaining.IndexOfAny(Path.DirectorySeparatorChar, Constants.UnixDirectorySeparator);
            ReadOnlySpan<char> segment = sepIdx >= 0 ? remaining[..sepIdx] : remaining;

            if (segment.Length > 2
                && segment[0] == '%'
                && segment[^1] == '%'
                && !segment[1..^1].Contains('%'))
            {
                return true;
            }

            if (sepIdx < 0)
                return false;

            remaining = remaining[(sepIdx + 1)..];
        }
    }

    private static SortedDictionary<string, string> LoadEnvironmentStringPaths()
    {
        SortedDictionary<string, string> dic = new(StringComparer.InvariantCultureIgnoreCase);
        string homedrive = Environment.GetEnvironmentVariable("HOMEDRIVE") ?? "C:\\";

        if (!homedrive.EndsWith('\\'))
            homedrive += '\\';

        foreach (DictionaryEntry special in Environment.GetEnvironmentVariables())
        {
            var path = special.Value!.ToString()!;
            // we add a trailing slash to the path to make sure drive paths become valid absolute paths.
            // for example, if %systemdrive% is C: we turn it to C:\
            if (!path.EndsWith('\\'))
                path += '\\';

            // if we don't have an absolute path, we use Path.GetFullPath to get one.
            // for example, if %homepath% is \Users\John we turn it to C:\Users\John
            // Add basepath for GetFullPath() to parse %HOMEPATH% correctly
            path = Path.IsPathFullyQualified(path) ? path : Path.GetFullPath(path, homedrive);

            if (Directory.Exists(path))
            {
                // Variables are returned with a mixture of all upper/lower case. 
                // Call ToUpper() to make the results look consistent
                dic.Add(special.Key.ToString()!.ToUpper(), path);
            }
        }

        return dic;
    }

    internal static List<Result> GetEnvironmentStringPathSuggestions(
        string querySearch,
        ResultManager resultManager,
        IStringMatcher matcher)
        => GetEnvironmentStringPathSuggestions(querySearch, EnvStringPaths, resultManager, matcher);

    internal static List<Result> GetEnvironmentStringPathSuggestions(
        string querySearch,
        IReadOnlyDictionary<string, string> envPaths,
        ResultManager resultManager,
        IStringMatcher matcher)
    {
        var results = new List<Result>();
        var search = querySearch;

        if (querySearch.EndsWith('%') && search.Length > 1)
        {
            // query starts and ends with a %, find an exact match from env-string paths
            search = querySearch.Substring(1, search.Length - 2);

            if (envPaths.TryGetValue(search, out var expandedPath))
            {
                results.Add(resultManager.CreateFolderResult($"%{search}%", expandedPath, expandedPath));
                return results;
            }
        }

        bool isSearch = querySearch != "%";
        search = isSearch ? search[1..] : "";

        if (!isSearch || string.IsNullOrWhiteSpace(search))
        {
            foreach (var p in envPaths)
            {
                results.Add(resultManager.CreateFolderResult($"%{p.Key}%", p.Value, p.Value, score: 0, addSelectedCount: false));
            }
            return results;
        }

        foreach (var p in envPaths)
        {
            MatchResult match = matcher.FuzzySearch(search, p.Key);
            if (match.IsThresholdMet)
            {
                results.Add(resultManager.CreateFolderResult($"%{p.Key}%", p.Value, p.Value, match.Score, addSelectedCount: true));
            }
        }

        return results;
    }
}

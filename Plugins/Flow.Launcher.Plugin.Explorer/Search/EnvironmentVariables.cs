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

    public static bool HasEnvironmentVar(ReadOnlySpan<char> search)
    {
        // Fast reject: most queries don't contain '%'
        if (search.IsEmpty || !search.Contains('%'))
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
        SortedDictionary<string, string> dic = new(StringComparer.OrdinalIgnoreCase);
        string homedrive = Environment.GetEnvironmentVariable("HOMEDRIVE") ?? "C:\\";

        if (!homedrive.EndsWith('\\'))
            homedrive += '\\';

        foreach (DictionaryEntry special in Environment.GetEnvironmentVariables())
        {
            if (special.Key is not string key || special.Value is not string rawPath || string.IsNullOrWhiteSpace(rawPath))
                continue;

            string path = rawPath.EndsWith('\\') ? rawPath : rawPath + '\\';

            // Only rooted values (e.g. "C:\Windows", "C:", or drive-relative "\Users\John" like %HOMEPATH%)
            // can resolve to directory paths; skip non-path variables such as counts or hostnames.
            if (!Path.IsPathRooted(path))
                continue;

            if (!Path.IsPathFullyQualified(path))
            {
                try
                {
                    path = Path.GetFullPath(path, homedrive);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    continue;
                }
            }

            if (Directory.Exists(path))
            {
                // Variables are returned with a mixture of upper/lower case.
                // Call ToUpperInvariant() to make the results look consistent.
                dic.TryAdd(key.ToUpperInvariant(), path);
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
        bool hasClosingPercent = querySearch.Length > 1 && querySearch.EndsWith('%');
        string search = hasClosingPercent
            ? querySearch[1..^1]
            : querySearch.Length > 1 ? querySearch[1..] : string.Empty;

        if (hasClosingPercent && envPaths.TryGetValue(search, out string? expandedPath))
        {
            return [resultManager.CreateFolderResult($"%{search}%", expandedPath, expandedPath)];
        }

        if (string.IsNullOrWhiteSpace(search))
        {
            List<Result> allResults = new(envPaths.Count);
            foreach (KeyValuePair<string, string> p in envPaths)
            {
                allResults.Add(resultManager.CreateFolderResult($"%{p.Key}%", p.Value, p.Value, score: 0, addSelectedCount: false));
            }
            return allResults;
        }

        List<Result> results = [];
        foreach (KeyValuePair<string, string> p in envPaths)
        {
            int score = matcher.FuzzySearch(search, p.Key);
            if (score > 0)
            {
                results.Add(resultManager.CreateFolderResult($"%{p.Key}%", p.Value, p.Value, score, addSelectedCount: true));
            }
        }

        return results;
    }
}

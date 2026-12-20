using System.IO;
using System.Runtime.CompilerServices;
using Flow.Launcher.Plugin.Explorer.Search.DirectoryInfo;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Plugin.Explorer.Search;

public class SearchManager(Settings settings, PluginInitContext context)
{
    internal PluginInitContext Context = context;
    internal Settings Settings = settings;

    /// <summary>
    /// Note: A path that ends with "\" and one that doesn't will not be regarded as equal.
    /// </summary>
    public class PathEqualityComparator : IEqualityComparer<Result>
    {
        public static PathEqualityComparator Default => field ??= new PathEqualityComparator();

        public bool Equals(Result? x, Result? y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x is null || y is null) return false;

            return x.Title.Equals(y.Title, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.SubTitle, y.SubTitle, StringComparison.OrdinalIgnoreCase);
        }

        public int GetHashCode(Result obj)
        {
            return HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Title),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.SubTitle ?? string.Empty));
        }
    }

    internal async IAsyncEnumerable<Result> SearchAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        bool isPathSearch = Path.IsPathFullyQualified(query.Search)
            || IsTildePath(query.Search)
            || EnvironmentVariables.IsEnvironmentVariableSearch(query.Search)
            || EnvironmentVariables.HasEnvironmentVar(query.Search);

        if (!isPathSearch)
            yield break;

        await foreach (Result result in PathSearchAsync(query, token).ConfigureAwait(false))
            yield return result;
    }

    internal static bool IsTildePath(ReadOnlySpan<char> search) =>
        search.Equals("~", StringComparison.Ordinal)
        || search.StartsWith("~/")
        || search.StartsWith("~\\");

    internal static string ExpandTildePath(string search, string? userProfilePath = null)
    {
        string home = string.IsNullOrEmpty(userProfilePath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : userProfilePath;

        if (string.IsNullOrEmpty(home))
            return search;

        home = home.TrimEnd(Path.DirectorySeparatorChar, Constants.UnixDirectorySeparator);

        if (search == "~")
            return home + Path.DirectorySeparatorChar;

        if (search.StartsWith("~/") || search.StartsWith("~\\"))
            return home + search[1..];

        return search;
    }

    internal static Result? TryCreateTildeResult(string? userProfilePath = null)
    {
        string expandedPath = ExpandTildePath("~", userProfilePath);
        return Directory.Exists(expandedPath)
            ? ResultManager.CreateFolderResult("~", expandedPath, expandedPath)
            : null;
    }

    private async IAsyncEnumerable<Result> PathSearchAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token = default)
    {
        string querySearch = query.Search;

        if (querySearch == "~")
        {
            if (TryCreateTildeResult() is { } tildeResult)
                yield return tildeResult;
            yield break;
        }

        if (EnvironmentVariables.IsEnvironmentVariableSearch(querySearch))
        {
            foreach (Result suggestion in EnvironmentVariables.GetEnvironmentStringPathSuggestions(querySearch, Context))
            {
                token.ThrowIfCancellationRequested();
                yield return suggestion;
            }
            yield break;
        }

        string path = IsTildePath(querySearch) ? ExpandTildePath(querySearch) : querySearch;

        // if user uses the unix directory separator, we need to convert it to windows directory separator
        path = path.Replace(Constants.UnixDirectorySeparator, Path.DirectorySeparatorChar);

        // Query is a location path with a full environment variable, eg. %appdata%\somefolder\, c:\users\%USERNAME%\downloads
        if (EnvironmentVariables.HasEnvironmentVar(path))
            path = Environment.ExpandEnvironmentVariables(path);

        // Check that actual location exists, otherwise directory search will throw directory not found exception
        string? parentDir = Path.GetDirectoryName(path);
        string dirPath = parentDir ?? path;
        if (!Directory.Exists(dirPath))
            yield break;

        string searchPart = parentDir is null
            ? string.Empty
            : path[(path.LastIndexOf(Path.DirectorySeparatorChar) + 1)..];
        bool isBrowse = string.IsNullOrWhiteSpace(searchPart);

        HashSet<Result> seenResults = new(PathEqualityComparator.Default);

        if (isBrowse)
        {
            string normalizedDirPath = dirPath.EndsWith(Path.DirectorySeparatorChar)
                ? dirPath
                : dirPath + Path.DirectorySeparatorChar;
            Result headerResult = normalizedDirPath.EndsWith(":\\")
                ? ResultManager.CreateDriveSpaceDisplayResult(normalizedDirPath)
                : ResultManager.CreateOpenCurrentFolderResult(normalizedDirPath);

            if (seenResults.Add(headerResult))
                yield return headerResult;
        }

        token.ThrowIfCancellationRequested();

        IEnumerable<SearchResult> directoryResult = DirectoryInfoSearch.Search(
            dirPath, searchPart, Context.API.StringMatcher, token, out bool isRecursive, Context.Logger);

        foreach (SearchResult directory in directoryResult)
        {
            token.ThrowIfCancellationRequested();

            Result result = ResultManager.CreateResult(directory, isRecursive, addSelectedCount: !isBrowse);
            if (seenResults.Add(result))
                yield return result;
        }
    }
}

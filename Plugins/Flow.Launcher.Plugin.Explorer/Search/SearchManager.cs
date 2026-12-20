using System.IO;
using System.Runtime.CompilerServices;
using Flow.Launcher.Plugin.Explorer.Search.DirectoryInfo;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Plugin.Explorer.Search;

public class SearchManager(ResultManager resultManager, PluginInitContext context)
{
    private readonly ResultManager _resultManager = resultManager;
    private readonly PluginInitContext _context = context;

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

    internal Result? TryCreateTildeResult(string? userProfilePath = null)
    {
        string expandedPath = ExpandTildePath("~", userProfilePath);
        return Directory.Exists(expandedPath)
            ? _resultManager.CreateFolderResult("~", expandedPath, expandedPath)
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
            foreach (Result suggestion in EnvironmentVariables.GetEnvironmentStringPathSuggestions(
                querySearch, _resultManager, _context.API.StringMatcher))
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

        if (isBrowse)
        {
            string normalizedDirPath = dirPath.EndsWith(Path.DirectorySeparatorChar)
                ? dirPath
                : dirPath + Path.DirectorySeparatorChar;
            Result headerResult = normalizedDirPath.EndsWith(":\\")
                ? _resultManager.CreateDriveSpaceDisplayResult(normalizedDirPath)
                : _resultManager.CreateOpenCurrentFolderResult(normalizedDirPath);

            yield return headerResult;
        }

        token.ThrowIfCancellationRequested();

        IEnumerable<SearchResult> directoryResult = DirectoryInfoSearch.Search(
            dirPath, searchPart, _context.API.StringMatcher, token, out bool isRecursive, _context.Logger);

        foreach (SearchResult directory in directoryResult)
        {
            token.ThrowIfCancellationRequested();
            yield return _resultManager.CreateResult(directory, isRecursive, addSelectedCount: !isBrowse);
        }
    }
}

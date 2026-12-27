using System.IO;
using System.Runtime.CompilerServices;
using PowerLauncher.Plugin.Explorer.Search.DirectoryInfo;
using PowerLauncher.PluginSDK;
using PowerLauncher.PluginSDK.Plugins;

namespace PowerLauncher.Plugin.Explorer.Search;

public class SearchManager
{
    private readonly ResultManager _resultManager;
    private readonly PluginInitContext _context;
    private readonly Func<IEnumerable<DriveEntry>> _driveProvider;

    public SearchManager(ResultManager resultManager, PluginInitContext context)
        : this(resultManager, context, ResultManager.GetDrives)
    {
    }

    internal SearchManager(
        ResultManager resultManager,
        PluginInitContext context,
        Func<IEnumerable<DriveEntry>> driveProvider)
    {
        _resultManager = resultManager;
        _context = context;
        _driveProvider = driveProvider;
    }

    internal async IAsyncEnumerable<Result> SearchAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        string querySearch = query.Search;
        bool hasActionKeyword = query.ActionKeyword.Length > 0;

        if (string.IsNullOrWhiteSpace(querySearch))
        {
            if (hasActionKeyword)
            {
                foreach (Result drive in SearchDrives(searchTerm: null, token))
                    yield return drive;
            }
            yield break;
        }

        if (querySearch == "~")
        {
            if (TryCreateTildeResult() is { } tildeResult)
                yield return tildeResult;
            yield break;
        }

        if (EnvironmentVariables.IsEnvironmentVariableSearch(querySearch))
        {
            foreach (Result suggestion in EnvironmentVariables.GetEnvironmentStringPathSuggestions(
                querySearch, _resultManager, _context.StringMatcher))
            {
                token.ThrowIfCancellationRequested();
                yield return suggestion;
            }
            yield break;
        }

        bool isTilde = IsTildePath(querySearch);
        bool hasEnvVar = EnvironmentVariables.HasEnvironmentVar(querySearch);
        if (!isTilde && !hasEnvVar && !Path.IsPathFullyQualified(querySearch))
        {
            if (hasActionKeyword)
            {
                foreach (Result drive in SearchDrives(querySearch, token))
                    yield return drive;
            }
            yield break;
        }

        string path = isTilde ? ExpandTildePath(querySearch) : querySearch;

        // if user uses the unix directory separator, we need to convert it to windows directory separator
        path = path.Replace(Constants.UnixDirectorySeparator, Path.DirectorySeparatorChar);

        // Query is a location path with a full environment variable, eg. %appdata%\somefolder\, c:\users\%USERNAME%\downloads
        if (hasEnvVar)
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
            Result headerResult = normalizedDirPath.EndsWith(":\\", StringComparison.Ordinal)
                ? _resultManager.CreateDriveSpaceDisplayResult(normalizedDirPath)
                : _resultManager.CreateOpenCurrentFolderResult(normalizedDirPath);

            yield return headerResult;
        }

        token.ThrowIfCancellationRequested();

        IEnumerable<SearchResult> directoryResult = DirectoryInfoSearch.Search(
            dirPath, searchPart, _context.StringMatcher, token, out bool isRecursive, _context.Logger);

        foreach (SearchResult directory in directoryResult)
        {
            token.ThrowIfCancellationRequested();
            yield return _resultManager.CreateResult(directory, isRecursive, addSelectedCount: !isBrowse);
        }
    }

    private IEnumerable<Result> SearchDrives(string? searchTerm, CancellationToken token)
    {
        bool isBrowse = string.IsNullOrWhiteSpace(searchTerm);

        foreach (DriveEntry drive in _driveProvider())
        {
            token.ThrowIfCancellationRequested();

            if (isBrowse)
            {
                yield return _resultManager.CreateDriveResult(drive, score: 0, addSelectedCount: false);
                continue;
            }

            ReadOnlySpan<char> driveLetter = drive.Path.AsSpan().TrimEnd(Path.DirectorySeparatorChar);
            int score = _context.StringMatcher.FuzzySearchBest(searchTerm, drive.Title, driveLetter);
            if (score > 0)
            {
                yield return _resultManager.CreateDriveResult(drive, score: score, addSelectedCount: true);
            }
        }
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

        if (search.StartsWith("~/", StringComparison.Ordinal) || search.StartsWith("~\\", StringComparison.Ordinal))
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
}

using System.IO;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Logging;

namespace Flow.Launcher.Plugin.Explorer.Search.DirectoryInfo;

public static class DirectoryInfoSearch
{
    internal static IEnumerable<SearchResult> Search(
        string directoryPath,
        string searchPart,
        IStringMatcher matcher,
        CancellationToken token,
        out bool isRecursive,
        Logger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(searchPart))
        {
            isRecursive = false;
            return BrowseDirectory(directoryPath, token, logger);
        }

        if (searchPart.StartsWith(Constants.RecursiveWildcard))
        {
            isRecursive = true;
            string recursiveSearch = searchPart[1..];
            if (string.IsNullOrWhiteSpace(recursiveSearch))
                return [];

            return SearchRecursive(directoryPath, recursiveSearch, matcher, token, logger);
        }

        isRecursive = false;
        return SearchDirectory(directoryPath, searchPart, matcher, token, logger);
    }

    private static IEnumerable<SearchResult> BrowseDirectory(
        string directoryPath,
        CancellationToken token,
        Logger? logger)
    {
        System.IO.DirectoryInfo dirInfo = new(directoryPath);
        EnumerationOptions options = new();

        foreach (FileSystemInfo entry in EnumerateFileSystemEntries(
            dirInfo.EnumerateDirectories("*", options), directoryPath, token, logger))
        {
            yield return CreateSearchResult(entry, score: 0);
        }

        foreach (FileSystemInfo entry in EnumerateFileSystemEntries(
            dirInfo.EnumerateFiles("*", options), directoryPath, token, logger))
        {
            yield return CreateSearchResult(entry, score: 0);
        }
    }

    private static IEnumerable<SearchResult> SearchDirectory(
        string directoryPath,
        string searchTerm,
        IStringMatcher matcher,
        CancellationToken token,
        Logger? logger)
    {
        System.IO.DirectoryInfo dirInfo = new(directoryPath);
        EnumerationOptions options = new();

        foreach (FileSystemInfo entry in EnumerateFileSystemEntries(
            dirInfo.EnumerateDirectories("*", options), directoryPath, token, logger))
        {
            MatchResult match = matcher.FuzzySearch(searchTerm, entry.Name);
            if (match.IsThresholdMet)
                yield return CreateSearchResult(entry, match.Score);
        }

        foreach (FileSystemInfo entry in EnumerateFileSystemEntries(
            dirInfo.EnumerateFiles("*", options), directoryPath, token, logger))
        {
            MatchResult match = matcher.FuzzySearch(searchTerm, entry.Name);
            if (match.IsThresholdMet)
                yield return CreateSearchResult(entry, match.Score);
        }
    }

    private static IEnumerable<SearchResult> SearchRecursive(
        string directoryPath,
        string searchTerm,
        IStringMatcher matcher,
        CancellationToken token,
        Logger? logger)
    {
        System.IO.DirectoryInfo dirInfo = new(directoryPath);
        EnumerationOptions options = new() { RecurseSubdirectories = true };

        foreach (FileSystemInfo entry in EnumerateFileSystemEntries(
            dirInfo.EnumerateFileSystemInfos("*", options), directoryPath, token, logger))
        {
            MatchResult match = matcher.FuzzySearch(searchTerm, entry.Name);
            if (match.IsThresholdMet)
                yield return CreateSearchResult(entry, match.Score);
        }
    }

    private static SearchResult CreateSearchResult(FileSystemInfo fileSystemInfo, int score)
    {
        return new SearchResult
        {
            FullPath = fileSystemInfo.FullName,
            Score = score,
            Type = fileSystemInfo switch
            {
                System.IO.DirectoryInfo { Parent: null } => ResultType.Volume,
                System.IO.DirectoryInfo => ResultType.Folder,
                FileInfo => ResultType.File,
                _ => throw new InvalidOperationException(
                    $"Unexpected FileSystemInfo type: {fileSystemInfo.GetType()}"),
            },
        };
    }

    private static IEnumerable<FileSystemInfo> EnumerateFileSystemEntries(
        IEnumerable<FileSystemInfo> entries,
        string path,
        CancellationToken token,
        Logger? logger)
    {
        IEnumerator<FileSystemInfo> enumerator;
        try
        {
            enumerator = entries.GetEnumerator();
        }
        catch (Exception e)
        {
            (logger ?? Main.Context?.Logger)?.LogError(e, $"Failed to search in path '{path}'");
            throw;
        }

        using (enumerator)
        {
            while (true)
            {
                FileSystemInfo fileSystemInfo;
                try
                {
                    if (!enumerator.MoveNext())
                        yield break;

                    fileSystemInfo = enumerator.Current;
                }
                catch (Exception e)
                {
                    (logger ?? Main.Context?.Logger)?.LogError(e, $"Failed to search in path '{path}'");
                    throw;
                }

                token.ThrowIfCancellationRequested();
                yield return fileSystemInfo;
            }
        }
    }
}

using System.IO;
using System.IO.Enumeration;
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
        // Single-pass enumeration returning folders before files without scanning the directory twice
        List<SearchResult> files = [];
        EnumerationOptions options = new();

        foreach (SearchResult result in EnumerateSinglePass(
            directoryPath, options, searchTerm: null, matcher: null, token, logger))
        {
            if (result.Type == ResultType.Folder)
                yield return result;
            else
                files.Add(result);
        }

        foreach (SearchResult file in files)
        {
            token.ThrowIfCancellationRequested();
            yield return file;
        }
    }

    private static IEnumerable<SearchResult> SearchDirectory(
        string directoryPath,
        string searchTerm,
        IStringMatcher matcher,
        CancellationToken token,
        Logger? logger)
    {
        List<SearchResult> files = [];
        EnumerationOptions options = new();

        foreach (SearchResult result in EnumerateSinglePass(
            directoryPath, options, searchTerm, matcher, token, logger))
        {
            if (result.Type == ResultType.Folder)
                yield return result;
            else
                files.Add(result);
        }

        foreach (SearchResult file in files)
        {
            token.ThrowIfCancellationRequested();
            yield return file;
        }
    }

    private static IEnumerable<SearchResult> SearchRecursive(
        string directoryPath,
        string searchTerm,
        IStringMatcher matcher,
        CancellationToken token,
        Logger? logger)
    {
        EnumerationOptions options = new() { RecurseSubdirectories = true };
        return EnumerateSinglePass(directoryPath, options, searchTerm, matcher, token, logger);
    }

    private static IEnumerable<SearchResult> EnumerateSinglePass(
        string directoryPath,
        EnumerationOptions options,
        string? searchTerm,
        IStringMatcher? matcher,
        CancellationToken token,
        Logger? logger)
    {
        IEnumerator<SearchResult?> enumerator;
        try
        {
            FileSystemEnumerable<SearchResult?> enumerable = new(
                directoryPath,
                (ref FileSystemEntry entry) =>
                {
                    token.ThrowIfCancellationRequested();

                    int score = 0;
                    if (searchTerm is not null && matcher is not null)
                    {
                        MatchResult match = matcher.FuzzySearch(searchTerm, entry.FileName);
                        if (!match.IsThresholdMet)
                            return null;

                        score = match.Score;
                    }

                    return new SearchResult
                    {
                        FullPath = entry.ToFullPath(),
                        Score = score,
                        Type = entry.IsDirectory ? ResultType.Folder : ResultType.File
                    };
                },
                options);

            enumerator = enumerable.GetEnumerator();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            (logger ?? Main.Context?.Logger)?.LogError(e, $"Failed to search in path '{directoryPath}'");
            throw;
        }

        using (enumerator)
        {
            while (true)
            {
                SearchResult? current;
                try
                {
                    if (!enumerator.MoveNext())
                        yield break;

                    current = enumerator.Current;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    (logger ?? Main.Context?.Logger)?.LogError(e, $"Failed to search in path '{directoryPath}'");
                    throw;
                }

                token.ThrowIfCancellationRequested();
                if (current.HasValue)
                    yield return current.Value;
            }
        }
    }
}

using System.IO;
using System.IO.Enumeration;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Logging;

namespace Flow.Launcher.Plugin.Explorer.Search.DirectoryInfo;

public static class DirectoryInfoSearch
{
    private static readonly EnumerationOptions ShallowOptions = new();
    private static readonly EnumerationOptions RecursiveOptions = new() { RecurseSubdirectories = true };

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
            return EnumerateFoldersFirst(directoryPath, searchTerm: null, matcher: null, token, logger);
        }

        ReadOnlySpan<char> trimmedSearch = searchPart.AsSpan().TrimStart();
        if (trimmedSearch.StartsWith(Constants.RecursiveWildcard))
        {
            isRecursive = true;
            ReadOnlySpan<char> recursiveSpan = trimmedSearch[1..].TrimStart();
            if (recursiveSpan.IsEmpty)
                return [];

            return SearchRecursive(directoryPath, recursiveSpan.ToString(), matcher, token, logger);
        }

        isRecursive = false;
        return EnumerateFoldersFirst(directoryPath, searchPart, matcher, token, logger);
    }

    private static IEnumerable<SearchResult> EnumerateFoldersFirst(
        string directoryPath,
        string? searchTerm,
        IStringMatcher? matcher,
        CancellationToken token,
        Logger? logger)
    {
        // Single-pass enumeration returning folders before files without scanning the directory twice
        List<SearchResult> files = [];

        foreach (SearchResult result in EnumerateSinglePass(
            directoryPath, ShallowOptions, searchTerm, matcher, token, logger))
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
        => EnumerateSinglePass(directoryPath, RecursiveOptions, searchTerm, matcher, token, logger);

    private static IEnumerable<SearchResult> EnumerateSinglePass(
        string directoryPath,
        EnumerationOptions options,
        string? searchTerm,
        IStringMatcher? matcher,
        CancellationToken token,
        Logger? logger)
    {
        IEnumerator<SearchResult> enumerator;
        try
        {
            int matchedScore = 0;
            FileSystemEnumerable<SearchResult> enumerable = new(
                directoryPath,
                (ref FileSystemEntry entry) => new SearchResult
                {
                    FullPath = entry.ToFullPath(),
                    Score = matchedScore,
                    Type = entry.IsDirectory ? ResultType.Folder : ResultType.File
                },
                options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                {
                    token.ThrowIfCancellationRequested();
                    if (searchTerm is null || matcher is null)
                        return true;

                    matchedScore = matcher.FuzzySearch(searchTerm, entry.FileName);
                    return matchedScore > 0;
                }
            };

            enumerator = enumerable.GetEnumerator();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            logger?.LogError(e, $"Failed to search in path '{directoryPath}'");
            throw;
        }

        using (enumerator)
        {
            while (true)
            {
                SearchResult current;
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
                    logger?.LogError(e, $"Failed to search in path '{directoryPath}'");
                    throw;
                }

                yield return current;
            }
        }
    }
}

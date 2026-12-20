using System.Collections.Frozen;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Core;

public static class QueryBuilder
{
    public static Query Build(string originalQuery, bool isRequery, FrozenDictionary<string, PluginMetadata> nonGlobalPlugins)
    {
        ReadOnlySpan<char> trimmedQuery = originalQuery.AsSpan().Trim();

        // Home query
        if (trimmedQuery.IsEmpty)
        {
            return new Query()
            {
                OriginalQuery = string.Empty,
                Search = string.Empty,
                ActionKeyword = string.Empty,
                IsReQuery = isRequery,
                IsHomeQuery = true,
            };
        }

        int firstWhitespace = FindFirstWhitespace(trimmedQuery);
        ReadOnlySpan<char> possibleActionKeyword = firstWhitespace >= 0
            ? trimmedQuery[..firstWhitespace]
            : trimmedQuery;

        string actionKeyword, search;
        var lookup = nonGlobalPlugins.GetAlternateLookup<ReadOnlySpan<char>>();
        if (lookup.TryGetValue(possibleActionKeyword, out PluginMetadata? metadata) && !metadata.Disabled)
        {
            // Query has the action keyword of a non-global plugin
            actionKeyword = firstWhitespace < 0 && trimmedQuery.Length == originalQuery.Length
                ? originalQuery
                : possibleActionKeyword.ToString();
            search = firstWhitespace >= 0
                ? trimmedQuery[(firstWhitespace + 1)..].TrimStart().ToString()
                : string.Empty;
        }
        // Allow queries with a single-character action keyword symbol. E.g. '>settings' ('>' is the action keyword)
        else if (possibleActionKeyword.Length >= 2
                && !char.IsLetterOrDigit(possibleActionKeyword[0])
                && lookup.TryGetValue(possibleActionKeyword[..1], out metadata)
                && !metadata.Disabled)
        {
            actionKeyword = possibleActionKeyword[..1].ToString();
            search = trimmedQuery[1..].TrimStart().ToString();
        }
        else
        {
            // No valid action keyword (global query)
            actionKeyword = string.Empty;
            search = trimmedQuery.Length == originalQuery.Length
                ? originalQuery
                : trimmedQuery.ToString();
        }

        return new Query()
        {
            OriginalQuery = originalQuery,
            Search = search,
            ActionKeyword = actionKeyword,
            IsReQuery = isRequery,
            IsHomeQuery = false,
        };
    }

    private static int FindFirstWhitespace(ReadOnlySpan<char> span)
    {
        for (int i = 0; i < span.Length; i++)
        {
            if (char.IsWhiteSpace(span[i]))
                return i;
        }

        return -1;
    }
}

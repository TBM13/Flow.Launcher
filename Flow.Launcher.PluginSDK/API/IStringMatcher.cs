namespace Flow.Launcher.PluginSDK.API;

/// <summary>
/// Performs fuzzy searching against strings.
/// </summary>
public interface IStringMatcher
{
    /// <summary>
    /// Performs a fuzzy search to calculate how similar
    /// <paramref name="query"/> is to <paramref name="candidate"/>.
    /// </summary>
    /// <returns>The match score, or <c>0</c> if the candidate does not match.</returns>
    int FuzzySearch(ReadOnlySpan<char> query, ReadOnlySpan<char> candidate);
    /// <summary>
    /// Performs a fuzzy search to calculate how similar <paramref name="query"/> is to all the candidates.
    /// </summary>
    /// <returns>The highest match score, or <c>0</c> if no candidate matches.</returns>
    int FuzzySearchBest(ReadOnlySpan<char> query, ReadOnlySpan<char> c1, ReadOnlySpan<char> c2);
    /// <summary>
    /// Performs a fuzzy search to calculate how similar <paramref name="query"/> is to all the candidates.
    /// </summary>
    /// <returns>The highest match score, or <c>0</c> if no candidate matches.</returns>
    int FuzzySearchBest(ReadOnlySpan<char> query,
        ReadOnlySpan<char> c1, ReadOnlySpan<char> c2, ReadOnlySpan<char> c3);
    /// <summary>
    /// Performs a fuzzy search to calculate how similar <paramref name="query"/> is to all the candidates.
    /// </summary>
    /// <returns>The highest match score, or <c>0</c> if no candidate matches.</returns>
    int FuzzySearchBest(ReadOnlySpan<char> query, string[] candidates);
}

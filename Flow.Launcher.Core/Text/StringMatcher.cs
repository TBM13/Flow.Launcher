using System.Buffers;
using System.Globalization;
using System.Text;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Core.Text;

public class StringMatcher(ISettingsAPI settings) : IStringMatcher
{
    private const int StackCharLimit = 512;
    private const int StackTokenLimit = 128;
    private const int MaxDpOperations = 16384;
    private const int NegInf = int.MinValue / 4;

    private const char LatinTableStart = '\u0080';
    private const char LatinTableEnd = '\u024F';
    private static readonly char[] LatinFoldTable = BuildLatinFoldTable();

    private readonly ISettingsAPI _settings = settings;

    private enum BoundaryKind : byte
    {
        None = 0,
        CamelOrDigit = 1,
        Delimiter = 2,
        WordStart = 3,
        StartOfString = 4
    }

    private readonly ref struct NormalizedQuery(
        ReadOnlySpan<char> chars,
        ReadOnlySpan<Range> tokenRanges,
        int nonSpaceCount)
    {
        public readonly ReadOnlySpan<char> Chars = chars;
        public readonly ReadOnlySpan<Range> TokenRanges = tokenRanges;
        public readonly int NonSpaceCount = nonSpaceCount;
    }

    public MatchResult FuzzySearch(ReadOnlySpan<char> query, ReadOnlySpan<char> candidate)
    {
        query = query.Trim();
        candidate = candidate.Trim();
        if (query.IsEmpty || candidate.IsEmpty)
            return default;

        char[]? rentedQueryChars = null;
        Range[]? rentedQueryTokens = null;
        try
        {
            Span<char> queryChars = query.Length <= StackCharLimit
                ? stackalloc char[StackCharLimit]
                : (rentedQueryChars = ArrayPool<char>.Shared.Rent(query.Length));

            int maxTokens = (query.Length + 1) / 2;
            Span<Range> queryTokens = maxTokens <= StackTokenLimit
                ? stackalloc Range[StackTokenLimit]
                : (rentedQueryTokens = ArrayPool<Range>.Shared.Rent(maxTokens));

            NormalizedQuery normalizedQuery = NormalizeQuery(query, queryChars, queryTokens);
            return FuzzySearchNormalized(in normalizedQuery, candidate);
        }
        finally
        {
            if (rentedQueryChars is not null)
                ArrayPool<char>.Shared.Return(rentedQueryChars);
            if (rentedQueryTokens is not null)
                ArrayPool<Range>.Shared.Return(rentedQueryTokens);
        }
    }

    public MatchResult FuzzySearchBest(ReadOnlySpan<char> query, ReadOnlySpan<char> c1, ReadOnlySpan<char> c2)
    {
        query = query.Trim();
        if (query.IsEmpty)
            return default;

        char[]? rentedQueryChars = null;
        Range[]? rentedQueryTokens = null;
        try
        {
            Span<char> queryChars = query.Length <= StackCharLimit
                ? stackalloc char[StackCharLimit]
                : (rentedQueryChars = ArrayPool<char>.Shared.Rent(query.Length));

            int maxTokens = (query.Length + 1) / 2;
            Span<Range> queryTokens = maxTokens <= StackTokenLimit
                ? stackalloc Range[StackTokenLimit]
                : (rentedQueryTokens = ArrayPool<Range>.Shared.Rent(maxTokens));

            NormalizedQuery normalizedQuery = NormalizeQuery(query, queryChars, queryTokens);
            if (normalizedQuery.Chars.IsEmpty)
                return default;

            MatchResult res1 = FuzzySearchNormalized(in normalizedQuery, c1.Trim());
            MatchResult res2 = FuzzySearchNormalized(in normalizedQuery, c2.Trim());
            return res1.Score >= res2.Score ? res1 : res2;
        }
        finally
        {
            if (rentedQueryChars is not null)
                ArrayPool<char>.Shared.Return(rentedQueryChars);
            if (rentedQueryTokens is not null)
                ArrayPool<Range>.Shared.Return(rentedQueryTokens);
        }
    }

    public MatchResult FuzzySearchBest(
        ReadOnlySpan<char> query, ReadOnlySpan<char> c1, ReadOnlySpan<char> c2, ReadOnlySpan<char> c3)
    {
        query = query.Trim();
        if (query.IsEmpty)
            return default;

        char[]? rentedQueryChars = null;
        Range[]? rentedQueryTokens = null;
        try
        {
            Span<char> queryChars = query.Length <= StackCharLimit
                ? stackalloc char[StackCharLimit]
                : (rentedQueryChars = ArrayPool<char>.Shared.Rent(query.Length));

            int maxTokens = (query.Length + 1) / 2;
            Span<Range> queryTokens = maxTokens <= StackTokenLimit
                ? stackalloc Range[StackTokenLimit]
                : (rentedQueryTokens = ArrayPool<Range>.Shared.Rent(maxTokens));

            NormalizedQuery normalizedQuery = NormalizeQuery(query, queryChars, queryTokens);
            if (normalizedQuery.Chars.IsEmpty)
                return default;

            MatchResult res1 = FuzzySearchNormalized(in normalizedQuery, c1.Trim());
            MatchResult res2 = FuzzySearchNormalized(in normalizedQuery, c2.Trim());
            MatchResult res3 = FuzzySearchNormalized(in normalizedQuery, c3.Trim());

            MatchResult best = res1.Score >= res2.Score ? res1 : res2;
            return best.Score >= res3.Score ? best : res3;
        }
        finally
        {
            if (rentedQueryChars is not null)
                ArrayPool<char>.Shared.Return(rentedQueryChars);
            if (rentedQueryTokens is not null)
                ArrayPool<Range>.Shared.Return(rentedQueryTokens);
        }
    }

    public MatchResult FuzzySearchBest(ReadOnlySpan<char> query, string[] candidates)
    {
        query = query.Trim();
        if (query.IsEmpty || candidates.Length == 0)
            return default;

        char[]? rentedQueryChars = null;
        Range[]? rentedQueryTokens = null;
        try
        {
            Span<char> queryChars = query.Length <= StackCharLimit
                ? stackalloc char[StackCharLimit]
                : (rentedQueryChars = ArrayPool<char>.Shared.Rent(query.Length));

            int maxTokens = (query.Length + 1) / 2;
            Span<Range> queryTokens = maxTokens <= StackTokenLimit
                ? stackalloc Range[StackTokenLimit]
                : (rentedQueryTokens = ArrayPool<Range>.Shared.Rent(maxTokens));

            NormalizedQuery normalizedQuery = NormalizeQuery(query, queryChars, queryTokens);
            if (normalizedQuery.Chars.IsEmpty)
                return default;

            MatchResult best = default;
            foreach (string candidate in candidates)
            {
                if (string.IsNullOrWhiteSpace(candidate))
                    continue;

                MatchResult res = FuzzySearchNormalized(in normalizedQuery, candidate.AsSpan().Trim());
                if (res.Score > best.Score)
                    best = res;
            }
            return best;
        }
        finally
        {
            if (rentedQueryChars is not null)
                ArrayPool<char>.Shared.Return(rentedQueryChars);
            if (rentedQueryTokens is not null)
                ArrayPool<Range>.Shared.Return(rentedQueryTokens);
        }
    }

    private MatchResult FuzzySearchNormalized(in NormalizedQuery query, ReadOnlySpan<char> candidate)
    {
        if (query.Chars.IsEmpty || query.TokenRanges.IsEmpty || candidate.IsEmpty)
            return default;

        char[]? rentedCandChars = null;
        byte[]? rentedBoundaries = null;
        bool[]? rentedIsAcronym = null;
        try
        {
            int len = candidate.Length;
            Span<char> candCharsBuf = len <= StackCharLimit
                ? stackalloc char[StackCharLimit]
                : (rentedCandChars = ArrayPool<char>.Shared.Rent(len));
            Span<byte> boundariesBuf = len <= StackCharLimit
                ? stackalloc byte[StackCharLimit]
                : (rentedBoundaries = ArrayPool<byte>.Shared.Rent(len));
            Span<bool> isAcronymBuf = len <= StackCharLimit
                ? stackalloc bool[StackCharLimit]
                : (rentedIsAcronym = ArrayPool<bool>.Shared.Rent(len));

            int candLen = NormalizeCandidate(
                candidate,
                candCharsBuf,
                boundariesBuf,
                isAcronymBuf,
                out int candNonSpaceCount);

            if (candLen == 0 || query.NonSpaceCount > candNonSpaceCount)
                return default;

            ReadOnlySpan<char> candChars = candCharsBuf[..candLen];
            ReadOnlySpan<byte> candBoundaries = boundariesBuf[..candLen];
            ReadOnlySpan<bool> candAcronyms = isAcronymBuf[..candLen];

            int threshold = (int)_settings.QuerySearchPrecision;
            int bestScore = query.TokenRanges.Length == 1
                ? ScoreSingleToken(query.Chars, query.NonSpaceCount, candChars, candBoundaries, candAcronyms)
                : ScoreMultiToken(in query, candChars, candBoundaries, candAcronyms, threshold);

            bool thresholdMet = bestScore > 0 && bestScore >= threshold;
            return new MatchResult(thresholdMet ? bestScore : 0, thresholdMet);
        }
        finally
        {
            if (rentedCandChars is not null)
                ArrayPool<char>.Shared.Return(rentedCandChars);
            if (rentedBoundaries is not null)
                ArrayPool<byte>.Shared.Return(rentedBoundaries);
            if (rentedIsAcronym is not null)
                ArrayPool<bool>.Shared.Return(rentedIsAcronym);
        }
    }

    private static int ScoreSingleToken(
        ReadOnlySpan<char> query,
        int queryNonSpaceCount,
        ReadOnlySpan<char> cand,
        ReadOnlySpan<byte> boundaries,
        ReadOnlySpan<bool> isAcronym)
    {
        int contiguous = ScoreContiguousMatch(query, cand, boundaries, default, out _, out _);
        int acronym = contiguous >= 100
            ? 0
            : AcronymMatch(query, queryNonSpaceCount, cand, isAcronym, default, default, out _);

        int best = Math.Max(contiguous, acronym);
        if (query.Length >= 2 && best < 95)
        {
            int fuzzy = ScoreFuzzySubsequence(query, cand, boundaries, default, out _, out _);
            if (fuzzy > best)
                best = fuzzy;
        }

        return best;
    }

    private static int ScoreMultiToken(
        in NormalizedQuery query,
        ReadOnlySpan<char> cand,
        ReadOnlySpan<byte> boundaries,
        ReadOnlySpan<bool> isAcronym,
        int threshold)
    {
        int phraseScore = ScoreContiguousMatch(query.Chars, cand, boundaries, default, out _, out _);
        int acronymScore = phraseScore >= 100
            ? 0
            : AcronymMatch(query.Chars, query.NonSpaceCount, cand, isAcronym, default, default, out _);

        int multiScore = ScorePerToken(in query, cand, boundaries, isAcronym, threshold);
        return Math.Max(phraseScore, Math.Max(acronymScore, multiScore));
    }

    private static int ScorePerToken(
        in NormalizedQuery query,
        ReadOnlySpan<char> cand,
        ReadOnlySpan<byte> boundaries,
        ReadOnlySpan<bool> isAcronym,
        int threshold)
    {
        int tokenCount = query.TokenRanges.Length;
        bool[]? rentedUsed = null;
        int[]? rentedOrder = null;
        int[]? rentedScores = null;
        int[]? rentedStarts = null;
        bool[]? rentedMatched = null;
        int[]? rentedFallbackContigStarts = null;
        int[]? rentedFallbackContigEnds = null;

        try
        {
            Span<bool> used = cand.Length <= StackCharLimit
                ? stackalloc bool[StackCharLimit]
                : (rentedUsed = ArrayPool<bool>.Shared.Rent(cand.Length));
            used = used[..cand.Length];
            used.Clear();

            Span<int> order = tokenCount <= StackTokenLimit
                ? stackalloc int[StackTokenLimit]
                : (rentedOrder = ArrayPool<int>.Shared.Rent(tokenCount));
            order = order[..tokenCount];

            Span<int> tokenScores = tokenCount <= StackTokenLimit
                ? stackalloc int[StackTokenLimit]
                : (rentedScores = ArrayPool<int>.Shared.Rent(tokenCount));
            tokenScores = tokenScores[..tokenCount];
            tokenScores.Clear();

            Span<int> tokenStarts = tokenCount <= StackTokenLimit
                ? stackalloc int[StackTokenLimit]
                : (rentedStarts = ArrayPool<int>.Shared.Rent(tokenCount));
            tokenStarts = tokenStarts[..tokenCount];
            tokenStarts.Clear();

            Span<bool> tokenMatched = tokenCount <= StackTokenLimit
                ? stackalloc bool[StackTokenLimit]
                : (rentedMatched = ArrayPool<bool>.Shared.Rent(tokenCount));
            tokenMatched = tokenMatched[..tokenCount];
            tokenMatched.Clear();

            Span<int> fallbackStarts = tokenCount <= StackTokenLimit
                ? stackalloc int[StackTokenLimit]
                : (rentedFallbackContigStarts = ArrayPool<int>.Shared.Rent(tokenCount));
            fallbackStarts = fallbackStarts[..tokenCount];

            Span<int> fallbackEnds = tokenCount <= StackTokenLimit
                ? stackalloc int[StackTokenLimit]
                : (rentedFallbackContigEnds = ArrayPool<int>.Shared.Rent(tokenCount));
            fallbackEnds = fallbackEnds[..tokenCount];

            for (int i = 0; i < tokenCount; i++)
                order[i] = i;

            // Sort token indices by token length descending so longer specific tokens claim words first
            for (int i = 1; i < tokenCount; i++)
            {
                int key = order[i];
                int keyLen = GetRangeLength(query.TokenRanges[key]);
                int j = i - 1;
                while (j >= 0 && GetRangeLength(query.TokenRanges[order[j]]) < keyLen)
                {
                    order[j + 1] = order[j];
                    j--;
                }
                order[j + 1] = key;
            }

            // Pass 1: Claim high-confidence contiguous matches first
            for (int idx = 0; idx < tokenCount; idx++)
            {
                int tIndex = order[idx];
                ReadOnlySpan<char> token = query.Chars[query.TokenRanges[tIndex]];
                int minPass1 = token.Length == 1 ? threshold : Math.Max(threshold, 50);

                int score = ScoreContiguousMatch(token, cand, boundaries, used, out int start, out int end);
                if (score > 0 && score >= minPass1)
                {
                    tokenScores[tIndex] = score;
                    tokenStarts[tIndex] = start;
                    tokenMatched[tIndex] = true;
                    used[start..end].Fill(true);
                }
                else
                {
                    tokenScores[tIndex] = score;
                    fallbackStarts[tIndex] = start;
                    fallbackEnds[tIndex] = end;
                }
            }

            // Pass 2: Match remaining tokens via acronym, fuzzy subsequence, or fallback contiguous
            bool[]? rentedAcroMask = null;
            try
            {
                Span<bool> acroMask = cand.Length <= StackCharLimit
                    ? stackalloc bool[StackCharLimit]
                    : (rentedAcroMask = ArrayPool<bool>.Shared.Rent(cand.Length));
                acroMask = acroMask[..cand.Length];

                for (int idx = 0; idx < tokenCount; idx++)
                {
                    int tIndex = order[idx];
                    if (tokenMatched[tIndex])
                        continue;

                    ReadOnlySpan<char> token = query.Chars[query.TokenRanges[tIndex]];
                    int minTokenThreshold = token.Length == 1
                        ? threshold
                        : Math.Min(threshold, 35);

                    int bestTokenScore = tokenScores[tIndex];
                    int bestStart = fallbackStarts[tIndex];
                    int bestEnd = fallbackEnds[tIndex];
                    int matchMode = bestTokenScore > 0 ? 1 : 0; // 1 = contiguous, 2 = acronym, 3 = fuzzy

                    acroMask.Clear();
                    int acroScore = AcronymMatch(
                        token, token.Length, cand, isAcronym, used, acroMask, out int acroStart);
                    if (acroScore > bestTokenScore)
                    {
                        bestTokenScore = acroScore;
                        bestStart = acroStart;
                        matchMode = 2;
                    }

                    int fuzzyStart = 0;
                    int fuzzyEnd = 0;
                    if (token.Length >= 2 && bestTokenScore < 95)
                    {
                        int fuzzyScore = ScoreFuzzySubsequence(
                            token, cand, boundaries, used, out fuzzyStart, out fuzzyEnd);
                        if (fuzzyScore > bestTokenScore)
                        {
                            bestTokenScore = fuzzyScore;
                            bestStart = fuzzyStart;
                            bestEnd = fuzzyEnd;
                            matchMode = 3;
                        }
                    }

                    if (bestTokenScore <= 0 || bestTokenScore < minTokenThreshold)
                        return 0;

                    tokenScores[tIndex] = bestTokenScore;
                    tokenStarts[tIndex] = bestStart;
                    tokenMatched[tIndex] = true;

                    switch (matchMode)
                    {
                        case 1:
                            used[bestStart..bestEnd].Fill(true);
                            break;
                        case 2:
                            for (int p = 0; p < cand.Length; p++)
                            {
                                if (acroMask[p])
                                    used[p] = true;
                            }
                            break;
                        case 3:
                            used[bestStart] = true;
                            if (bestEnd > bestStart)
                                used[bestEnd - 1] = true;
                            break;
                    }
                }
            }
            finally
            {
                if (rentedAcroMask is not null)
                    ArrayPool<bool>.Shared.Return(rentedAcroMask);
            }

            long scoreSum = 0;
            for (int i = 0; i < tokenCount; i++)
                scoreSum += tokenScores[i];

            int avgScore = (int)Math.Round((double)scoreSum / tokenCount, MidpointRounding.AwayFromZero);

            int inversions = 0;
            for (int a = 0; a < tokenCount; a++)
            {
                for (int b = a + 1; b < tokenCount; b++)
                {
                    if (tokenStarts[a] > tokenStarts[b])
                        inversions++;
                }
            }

            int orderPenalty = Math.Min(inversions * 5, 15);
            return Math.Max(1, avgScore - orderPenalty);
        }
        finally
        {
            if (rentedUsed is not null)
                ArrayPool<bool>.Shared.Return(rentedUsed);
            if (rentedOrder is not null)
                ArrayPool<int>.Shared.Return(rentedOrder);
            if (rentedScores is not null)
                ArrayPool<int>.Shared.Return(rentedScores);
            if (rentedStarts is not null)
                ArrayPool<int>.Shared.Return(rentedStarts);
            if (rentedMatched is not null)
                ArrayPool<bool>.Shared.Return(rentedMatched);
            if (rentedFallbackContigStarts is not null)
                ArrayPool<int>.Shared.Return(rentedFallbackContigStarts);
            if (rentedFallbackContigEnds is not null)
                ArrayPool<int>.Shared.Return(rentedFallbackContigEnds);
        }
    }

    private static int ScoreContiguousMatch(
        ReadOnlySpan<char> query,
        ReadOnlySpan<char> cand,
        ReadOnlySpan<byte> boundaries,
        ReadOnlySpan<bool> usedMask,
        out int bestStart,
        out int bestEnd)
    {
        bestStart = 0;
        bestEnd = 0;
        int m = query.Length;
        int n = cand.Length;
        if (m == 0 || m > n)
            return 0;

        int bestScore = 0;
        int searchOffset = 0;
        int wordsBefore = 0;
        int countedUpTo = 0;

        while (searchOffset <= n - m)
        {
            int relIndex = cand[searchOffset..].IndexOf(query);
            if (relIndex < 0)
                break;

            int pos = searchOffset + relIndex;
            int end = pos + m;

            while (countedUpTo < pos)
            {
                if (cand[countedUpTo] == ' ')
                    wordsBefore++;
                countedUpTo++;
            }

            bool overlapsUsed = false;
            if (!usedMask.IsEmpty)
            {
                for (int k = pos; k < end; k++)
                {
                    if (usedMask[k])
                    {
                        overlapsUsed = true;
                        break;
                    }
                }
            }

            if (!overlapsUsed)
            {
                BoundaryKind startBoundary = (BoundaryKind)boundaries[pos];
                bool endsAtBoundary = end == n
                    || cand[end] == ' '
                    || IsDelimiter(cand[end])
                    || (BoundaryKind)boundaries[end] >= BoundaryKind.CamelOrDigit;

                int baseScore;
                if (pos == 0 && end == n)
                {
                    baseScore = 150;
                }
                else if (pos == 0)
                {
                    baseScore = endsAtBoundary ? 130 : 115;
                }
                else if (startBoundary == BoundaryKind.WordStart)
                {
                    baseScore = endsAtBoundary ? 110 : 95;
                }
                else if (startBoundary is BoundaryKind.Delimiter or BoundaryKind.CamelOrDigit)
                {
                    baseScore = endsAtBoundary ? 95 : 82;
                }
                else
                {
                    int distFromWordStart = 0;
                    for (int k = pos - 1; k >= 0 && cand[k] != ' '; k--)
                        distFromWordStart++;

                    int midLenBonus = m >= 3 ? Math.Min((m - 2) * 3, 12) : 0;
                    int endBonus = m >= 2 && endsAtBoundary ? 8 : 0;
                    baseScore = 45 + midLenBonus + endBonus - Math.Min(distFromWordStart, 10);
                }

                int coverageBonus = (int)Math.Round(15.0 * m / n, MidpointRounding.AwayFromZero);
                int wordPenalty = Math.Min(wordsBefore * 2, 16);
                int totalScore = Math.Max(1, baseScore + coverageBonus - wordPenalty);

                if (totalScore > bestScore)
                {
                    bestScore = totalScore;
                    bestStart = pos;
                    bestEnd = end;
                }
            }

            searchOffset = pos + 1;
        }

        return bestScore;
    }

    private static int AcronymMatch(
        ReadOnlySpan<char> query,
        int queryNonSpaceCount,
        ReadOnlySpan<char> cand,
        ReadOnlySpan<bool> isAcronym,
        ReadOnlySpan<bool> usedMask,
        Span<bool> markMatchedMask,
        out int firstMatchPos)
    {
        firstMatchPos = -1;
        if (queryNonSpaceCount == 0 || queryNonSpaceCount > cand.Length)
            return 0;

        int qIndex = 0;
        while (qIndex < query.Length && query[qIndex] == ' ')
            qIndex++;

        int candidateAcronymsCount = 0;
        for (int j = 0; j < cand.Length; j++)
        {
            if (!usedMask.IsEmpty && usedMask[j])
                continue;
            if (cand[j] == ' ' || !isAcronym[j])
                continue;

            candidateAcronymsCount++;
            if (qIndex < query.Length && query[qIndex] == cand[j])
            {
                if (firstMatchPos < 0)
                    firstMatchPos = j;
                if (!markMatchedMask.IsEmpty)
                    markMatchedMask[j] = true;

                qIndex++;
                while (qIndex < query.Length && query[qIndex] == ' ')
                    qIndex++;
            }
        }

        if (qIndex < query.Length || candidateAcronymsCount == 0)
            return 0;

        return (int)Math.Round((queryNonSpaceCount * 100.0) / candidateAcronymsCount, MidpointRounding.AwayFromZero);
    }

    private static int ScoreFuzzySubsequence(
        ReadOnlySpan<char> query,
        ReadOnlySpan<char> cand,
        ReadOnlySpan<byte> boundaries,
        ReadOnlySpan<bool> usedMask,
        out int bestStart,
        out int bestEnd)
    {
        bestStart = 0;
        bestEnd = 0;

        int m = query.Length;
        int n = cand.Length;
        if (m < 2 || m > n)
            return 0;

        // O(n) pre-check: verify all characters of query appear in order in unused positions
        int firstPos = -1;
        int forwardEnd = -1;
        int qi = 0;
        for (int j = 0; j < n; j++)
        {
            if (!usedMask.IsEmpty && usedMask[j])
                continue;
            if (cand[j] != query[qi])
                continue;

            if (qi == 0)
                firstPos = j;
            qi++;
            if (qi == m)
            {
                forwardEnd = j + 1;
                break;
            }
        }

        if (qi < m)
            return 0;

        int lastPos = forwardEnd - 1;
        char lastChar = query[m - 1];
        for (int j = n - 1; j >= forwardEnd; j--)
        {
            if ((!usedMask.IsEmpty && usedMask[j]) || cand[j] != lastChar)
                continue;

            lastPos = j;
            break;
        }

        int w = lastPos - firstPos + 1;
        if (m * w > MaxDpOperations)
        {
            bestStart = firstPos;
            bestEnd = forwardEnd;
            int fallbackSpan = bestEnd - bestStart;
            int fallbackExcess = Math.Max(0, fallbackSpan - 2 * m);
            int fallbackScore = 30 + (int)Math.Round(20.0 * m / n, MidpointRounding.AwayFromZero) - fallbackExcess * 2;
            return Math.Clamp(fallbackScore, 1, 95);
        }

        const int BaseMatch = 10;
        const int ConsecBonus = 10;
        const int GapStart = 2;
        const int GapExt = 3;

        int[]? rentedPrevDiag = null;
        int[]? rentedCurrDiag = null;
        int[]? rentedPrevStart = null;
        int[]? rentedCurrStart = null;
        try
        {
            Span<int> prevDiag = w <= StackCharLimit
                ? stackalloc int[StackCharLimit]
                : (rentedPrevDiag = ArrayPool<int>.Shared.Rent(w));
            prevDiag = prevDiag[..w];

            Span<int> currDiag = w <= StackCharLimit
                ? stackalloc int[StackCharLimit]
                : (rentedCurrDiag = ArrayPool<int>.Shared.Rent(w));
            currDiag = currDiag[..w];

            Span<int> prevStart = w <= StackCharLimit
                ? stackalloc int[StackCharLimit]
                : (rentedPrevStart = ArrayPool<int>.Shared.Rent(w));
            prevStart = prevStart[..w];

            Span<int> currStart = w <= StackCharLimit
                ? stackalloc int[StackCharLimit]
                : (rentedCurrStart = ArrayPool<int>.Shared.Rent(w));
            currStart = currStart[..w];

            char q0 = query[0];
            for (int col = 0; col < w; col++)
            {
                int j = firstPos + col;
                if ((usedMask.IsEmpty || !usedMask[j]) && cand[j] == q0)
                {
                    prevDiag[col] = BaseMatch + GetBoundaryBonus((BoundaryKind)boundaries[j]);
                    prevStart[col] = j;
                }
                else
                {
                    prevDiag[col] = NegInf;
                    prevStart[col] = -1;
                }
            }

            for (int i = 1; i < m; i++)
            {
                int bestGap = NegInf;
                int bestGapStart = -1;
                currDiag[0] = NegInf;
                currStart[0] = -1;
                char targetChar = query[i];

                for (int col = 1; col < w; col++)
                {
                    if (bestGap > NegInf)
                        bestGap -= GapExt;

                    if (col >= 2 && prevDiag[col - 2] > NegInf)
                    {
                        int candidateGap = prevDiag[col - 2] - GapStart - GapExt;
                        if (candidateGap > bestGap)
                        {
                            bestGap = candidateGap;
                            bestGapStart = prevStart[col - 2];
                        }
                    }

                    int j = firstPos + col;
                    if ((!usedMask.IsEmpty && usedMask[j]) || cand[j] != targetChar)
                    {
                        currDiag[col] = NegInf;
                        currStart[col] = -1;
                        continue;
                    }

                    int consec = prevDiag[col - 1] > NegInf
                        ? prevDiag[col - 1] + BaseMatch + ConsecBonus
                        : NegInf;

                    int nonConsec = bestGap > NegInf
                        ? bestGap + BaseMatch + GetBoundaryBonus((BoundaryKind)boundaries[j])
                        : NegInf;

                    if (consec >= nonConsec && consec > NegInf)
                    {
                        currDiag[col] = consec;
                        currStart[col] = prevStart[col - 1];
                    }
                    else if (nonConsec > NegInf)
                    {
                        currDiag[col] = nonConsec;
                        currStart[col] = bestGapStart;
                    }
                    else
                    {
                        currDiag[col] = NegInf;
                        currStart[col] = -1;
                    }
                }

                Span<int> tmpDiag = prevDiag;
                prevDiag = currDiag;
                currDiag = tmpDiag;

                Span<int> tmpStart = prevStart;
                prevStart = currStart;
                currStart = tmpStart;
            }

            int bestRaw = NegInf;
            int bestCol = -1;
            for (int col = m - 1; col < w; col++)
            {
                if (prevDiag[col] > bestRaw)
                {
                    bestRaw = prevDiag[col];
                    bestCol = col;
                }
            }

            if (bestCol < 0)
            {
                bestStart = firstPos;
                bestEnd = forwardEnd;
                return 1;
            }

            bestStart = prevStart[bestCol];
            bestEnd = firstPos + bestCol + 1;

            if (bestRaw <= 0)
                return 1;

            int span = bestEnd - bestStart;
            int excessSkip = Math.Max(0, span - 2 * m);
            int maxRaw = 20 * m;
            int score = (int)Math.Round(bestRaw * 100.0 / maxRaw, MidpointRounding.AwayFromZero)
                + (int)Math.Round(20.0 * m / n, MidpointRounding.AwayFromZero)
                - excessSkip * 2;

            return Math.Clamp(score, 1, 95);
        }
        finally
        {
            if (rentedPrevDiag is not null)
                ArrayPool<int>.Shared.Return(rentedPrevDiag);
            if (rentedCurrDiag is not null)
                ArrayPool<int>.Shared.Return(rentedCurrDiag);
            if (rentedPrevStart is not null)
                ArrayPool<int>.Shared.Return(rentedPrevStart);
            if (rentedCurrStart is not null)
                ArrayPool<int>.Shared.Return(rentedCurrStart);
        }
    }

    private static NormalizedQuery NormalizeQuery(
        ReadOnlySpan<char> raw,
        Span<char> outChars,
        Span<Range> tokenRanges)
    {
        int outLen = 0;
        int nonSpaceCount = 0;
        int tokenCount = 0;
        int tokenStart = -1;
        bool pendingSpace = false;

        for (int i = 0; i < raw.Length; i++)
        {
            char orig = raw[i];
            if (char.IsWhiteSpace(orig))
            {
                if (tokenStart != -1)
                {
                    if (tokenCount < tokenRanges.Length)
                        tokenRanges[tokenCount++] = new Range(tokenStart, outLen);
                    tokenStart = -1;
                    pendingSpace = true;
                }
                continue;
            }

            if (IsNonSpacingMark(orig))
                continue;

            if (pendingSpace)
            {
                outChars[outLen++] = ' ';
                pendingSpace = false;
            }

            if (tokenStart == -1)
                tokenStart = outLen;

            outChars[outLen++] = FoldChar(orig);
            nonSpaceCount++;
        }

        if (tokenStart != -1 && tokenCount < tokenRanges.Length)
            tokenRanges[tokenCount++] = new Range(tokenStart, outLen);

        return new NormalizedQuery(outChars[..outLen], tokenRanges[..tokenCount], nonSpaceCount);
    }

    private static int NormalizeCandidate(
        ReadOnlySpan<char> raw,
        Span<char> outChars,
        Span<byte> boundaries,
        Span<bool> isAcronym,
        out int nonSpaceCount)
    {
        int outLen = 0;
        nonSpaceCount = 0;
        bool pendingSpace = false;
        char prevNonMarkOrig = '\0';

        for (int i = 0; i < raw.Length; i++)
        {
            char orig = raw[i];
            if (char.IsWhiteSpace(orig))
            {
                if (outLen > 0)
                    pendingSpace = true;
                continue;
            }

            if (IsNonSpacingMark(orig))
                continue;

            bool afterSpace = pendingSpace;
            if (pendingSpace)
            {
                outChars[outLen] = ' ';
                boundaries[outLen] = (byte)BoundaryKind.None;
                isAcronym[outLen] = false;
                outLen++;
                pendingSpace = false;
            }

            BoundaryKind boundary;
            if (outLen == 0)
            {
                boundary = BoundaryKind.StartOfString;
            }
            else if (afterSpace)
            {
                boundary = BoundaryKind.WordStart;
            }
            else if (IsDelimiter(prevNonMarkOrig))
            {
                boundary = BoundaryKind.Delimiter;
            }
            else if ((char.IsUpper(orig) && (char.IsLower(prevNonMarkOrig) || NextNonMarkIsLower(raw, i)))
                || (char.IsDigit(orig) && char.IsLetter(prevNonMarkOrig))
                || (char.IsLetter(orig) && char.IsDigit(prevNonMarkOrig)))
            {
                boundary = BoundaryKind.CamelOrDigit;
            }
            else
            {
                boundary = BoundaryKind.None;
            }

            outChars[outLen] = FoldChar(orig);
            boundaries[outLen] = (byte)boundary;
            isAcronym[outLen] = boundary >= BoundaryKind.Delimiter || char.IsUpper(orig) || char.IsDigit(orig);
            outLen++;
            nonSpaceCount++;
            prevNonMarkOrig = orig;
        }

        return outLen;
    }

    private static bool NextNonMarkIsLower(ReadOnlySpan<char> raw, int currentIndex)
    {
        for (int k = currentIndex + 1; k < raw.Length; k++)
        {
            char c = raw[k];
            if (IsNonSpacingMark(c))
                continue;
            return char.IsLower(c);
        }
        return false;
    }

    private static int GetBoundaryBonus(BoundaryKind boundary) => boundary switch
    {
        BoundaryKind.StartOfString => 10,
        BoundaryKind.WordStart => 8,
        BoundaryKind.Delimiter => 7,
        BoundaryKind.CamelOrDigit => 6,
        _ => 0
    };

    private static int GetRangeLength(Range range) => range.End.Value - range.Start.Value;

    private static bool IsDelimiter(char c) => c is '-' or '_' or '.' or '/' or '\\' or ':' or '(' or ')' or '[' or ']' or ',' or ';';

    private static bool IsNonSpacingMark(char c) =>
        c >= '\u0300' && CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark;

    private static char FoldChar(char c)
    {
        if (c < 128)
            return (uint)(c - 'A') <= ('Z' - 'A') ? (char)(c | 0x20) : c;

        if (c <= LatinTableEnd)
            return LatinFoldTable[c - LatinTableStart];

        return char.ToLowerInvariant(c);
    }

    private static char[] BuildLatinFoldTable()
    {
        char[] table = new char[LatinTableEnd - LatinTableStart + 1];
        for (int i = 0; i < table.Length; i++)
        {
            char c = (char)(LatinTableStart + i);
            string decomposed = c.ToString().Normalize(NormalizationForm.FormD);
            char folded = '\0';
            foreach (char dc in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(dc) != UnicodeCategory.NonSpacingMark)
                {
                    folded = char.ToLowerInvariant(dc);
                    break;
                }
            }
            table[i] = folded != '\0' ? folded : char.ToLowerInvariant(c);
        }
        return table;
    }
}

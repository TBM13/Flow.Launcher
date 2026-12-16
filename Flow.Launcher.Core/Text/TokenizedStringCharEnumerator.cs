namespace Flow.Launcher.Core.Text;

public ref struct TokenizedStringCharEnumerator
{
    private readonly ReadOnlySpan<char> _source;
    private readonly ReadOnlySpan<Range> _tokenRanges;
    private int _tokenRangeIndex;
    private int _charIndex;

    public TokenizedStringCharEnumerator(
        ReadOnlySpan<char> source, ReadOnlySpan<Range> tokenRanges, int startIndex = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(startIndex);
        _source = source;
        _tokenRanges = tokenRanges;

        if (startIndex == 0)
        {
            _tokenRangeIndex = 0;
            _charIndex = -1;
            return;
        }

        int remaining = startIndex;
        int tokenIndex = 0;
        while (tokenIndex < tokenRanges.Length)
        {
            Range range = tokenRanges[tokenIndex];
            int tokenLen = range.End.Value - range.Start.Value;
            if (remaining < tokenLen)
            {
                _tokenRangeIndex = tokenIndex;
                _charIndex = remaining - 1;
                return;
            }

            if (remaining == tokenLen && tokenIndex + 1 < tokenRanges.Length)
            {
                _tokenRangeIndex = tokenIndex;
                _charIndex = tokenLen - 1;
                return;
            }

            remaining -= tokenLen + 1;
            tokenIndex++;
        }

        _tokenRangeIndex = tokenRanges.Length;
        _charIndex = -1;
    }

    public char Previous { get; private set; }
    public char Current { get; private set; }

    public readonly TokenizedStringCharEnumerator GetEnumerator() => this;

    public bool MoveNext()
    {
        while (_tokenRangeIndex < _tokenRanges.Length)
        {
            ReadOnlySpan<char> token = _source[_tokenRanges[_tokenRangeIndex]];
            // Yield chars of the current token
            if (++_charIndex < token.Length)
            {
                Previous = Current;
                Current = token[_charIndex];
                return true;
            }

            // Move to next token
            _tokenRangeIndex++;
            _charIndex = -1;

            // Inject space between tokens
            if (_tokenRangeIndex < _tokenRanges.Length)
            {
                Previous = Current;
                Current = ' ';
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns true when the current character is:
    /// <list type="bullet">
    /// <item>The first character of a token</item>
    /// <item>An uppercase letter</item>
    /// <item>A digit</item>
    /// </list>
    /// </summary>
    public readonly bool IsCurrentCharAcronym()
    {
        return (_charIndex == 0)
            || char.IsUpper(Current)
            || char.IsDigit(Current);
    }
}

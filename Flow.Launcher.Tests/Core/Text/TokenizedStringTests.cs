using Flow.Launcher.Core.Text;

namespace Flow.Launcher.Tests.Core.Text;

public class TokenizedStringTests
{
    [Fact]
    public void Tokenize_HandlesEmptyWhitespaceSingleAndMultipleTokens()
    {
        Span<Range> ranges = stackalloc Range[16];

        TokenizedString empty = TokenizedString.Tokenize(string.Empty, ranges);
        Assert.Equal(0, empty.TokenCount);
        Assert.Equal(0, empty.CharCount);
        Assert.Equal(0, empty.CharCountWithoutSpaces);
        Assert.Equal(string.Empty, empty.ToString());

        TokenizedString spaces = TokenizedString.Tokenize("   \t\r\n  ", ranges);
        Assert.Equal(0, spaces.TokenCount);
        Assert.Equal(string.Empty, spaces.ToString());

        TokenizedString single = TokenizedString.Tokenize("  Store  ", ranges);
        Assert.Equal(1, single.TokenCount);
        Assert.Equal(5, single.CharCount);
        Assert.Equal(5, single.CharCountWithoutSpaces);
        Assert.Equal("Store", single[0].ToString());
        Assert.Equal("Store", single.ToString());

        TokenizedString multi = TokenizedString.Tokenize("  Microsoft   \t  Store  ", ranges);
        Assert.Equal(2, multi.TokenCount);
        Assert.Equal(15, multi.CharCount);
        Assert.Equal(14, multi.CharCountWithoutSpaces);
        Assert.Equal("Microsoft", multi[0].ToString());
        Assert.Equal("Store", multi[1].ToString());
        Assert.Equal("Microsoft Store", multi.ToString());
    }

    [Fact]
    public void Tokenize_HonorsMaxTokens()
    {
        Span<Range> ranges = stackalloc Range[8];
        TokenizedString limited = TokenizedString.Tokenize("one two three four", ranges, maxTokens: 2);

        Assert.Equal(2, limited.TokenCount);
        Assert.Equal("one", limited[0].ToString());
        Assert.Equal("two", limited[1].ToString());
    }

    [Fact]
    public void TokenizedStringEnumerator_YieldsAllTokensInOrder()
    {
        Span<Range> ranges = stackalloc Range[16];
        TokenizedString empty = TokenizedString.Tokenize(string.Empty, ranges);
        List<string> emptyTokens = [];
        foreach (ReadOnlySpan<char> token in empty)
            emptyTokens.Add(token.ToString());
        Assert.Empty(emptyTokens);

        TokenizedString single = TokenizedString.Tokenize("Store", ranges);
        List<string> singleTokens = [];
        foreach (ReadOnlySpan<char> token in single)
            singleTokens.Add(token.ToString());
        Assert.Equal(["Store"], singleTokens);

        TokenizedString multi = TokenizedString.Tokenize("Servicio de administración de conectividad móvil", ranges);
        List<string> multiTokens = [];
        foreach (ReadOnlySpan<char> token in multi)
            multiTokens.Add(token.ToString());
        Assert.Equal(["Servicio", "de", "administración", "de", "conectividad", "móvil"], multiTokens);
    }

    [Theory]
    [InlineData("Microsoft Store", 0, "Microsoft Store")]
    [InlineData("Microsoft Store", 4, "osoft Store")]
    [InlineData("Microsoft Store", 9, " Store")]
    [InlineData("Microsoft Store", 10, "Store")]
    [InlineData("Microsoft Store", 14, "e")]
    [InlineData("Microsoft Store", 15, "")]
    [InlineData("Microsoft Store", 100, "")]
    [InlineData("Servicio de administración de conectividad móvil", 30, "conectividad móvil")]
    [InlineData("  one   two   three  ", 4, "two three")]
    [InlineData("", 0, "")]
    [InlineData("", 5, "")]
    public void CharEnumerator_WithStartIndex_YieldsExpectedSuffix(string input, int startIndex, string expected)
    {
        Span<Range> ranges = stackalloc Range[32];
        TokenizedString tokenized = TokenizedString.Tokenize(input, ranges);

        List<char> chars = [];
        TokenizedStringCharEnumerator enumerator = tokenized.GetCharEnumerator(startIndex);
        while (enumerator.MoveNext())
            chars.Add(enumerator.Current);

        Assert.Equal(expected, new string(chars.ToArray()));
    }

    [Fact]
    public void CharEnumerator_WithStartIndexAtTokenStart_MarksFirstCharAsAcronym()
    {
        Span<Range> ranges = stackalloc Range[16];
        TokenizedString tokenized = TokenizedString.Tokenize("Microsoft Store", ranges);

        TokenizedStringCharEnumerator enumerator = tokenized.GetCharEnumerator(10);
        Assert.True(enumerator.MoveNext());
        Assert.Equal('S', enumerator.Current);
        Assert.True(enumerator.IsCurrentCharAcronym());

        Assert.True(enumerator.MoveNext());
        Assert.Equal('t', enumerator.Current);
        Assert.False(enumerator.IsCurrentCharAcronym());
    }

    [Fact]
    public void CharEnumerator_NegativeStartIndex_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            Span<Range> ranges = stackalloc Range[4];
            TokenizedString tokenized = TokenizedString.Tokenize("abc", ranges);
            _ = tokenized.GetCharEnumerator(-1);
        });
    }
}

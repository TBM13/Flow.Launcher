namespace Flow.Launcher.Core.Text;

public static class GlyphUtils
{
    /// <summary>
    /// Determines whether the specified input is a single glyph character in the Unicode Private Use Area (PUA).
    /// </summary>
    public static bool IsGlyph(ReadOnlySpan<char> input)
        => input is [>= '\uE000' and <= '\uF8FF'];
}

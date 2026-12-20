using System.Globalization;

namespace Flow.Launcher.Plugin.ColorPicker.Core;

/// <summary>
/// Parses color strings across HEX, RGB(A), HSL(A), HSV/HSB, CMYK, VEC4, and named CSS colors.
/// </summary>
public static class ColorParser
{
    /// <summary>
    /// Strict parser suitable for global Flow Launcher queries without an action keyword.
    /// Requires explicit color syntax (e.g. #RRGGBB, rgb(...), hsl(...), hsv(...), cmyk(...), vec4(...))
    /// so ordinary words or hex numbers do not trigger false positives.
    /// </summary>
    public static bool TryParseStrict(string? input, out ColorModel color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        ReadOnlySpan<char> span = input.AsSpan().Trim();
        if (span.Length < 4)
            return false;

        if (span[0] == '#')
            return TryParseHex(span[1..], out color);

        return TryParseFunctional(span, out color);
    }

    /// <summary>
    /// Relaxed parser suitable for explicit "color &lt;value&gt;" queries or editor HEX text input.
    /// Accepts strict formats, bare 3/4/6/8-digit hex strings, and CSS named colors.
    /// </summary>
    public static bool TryParseRelaxed(string? input, out ColorModel color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        ReadOnlySpan<char> span = input.AsSpan().Trim();
        if (TryParseStrict(input, out color))
            return true;

        if (span.Length is 3 or 4 or 6 or 8 && TryParseHex(span, out color))
            return true;

        if (ColorNameHelper.TryGetByName(span.ToString(), out NamedColor named))
        {
            color = named.Color;
            return true;
        }

        return false;
    }

    public static bool TryParseHex(ReadOnlySpan<char> hex, out ColorModel color)
    {
        color = default;
        if (hex.StartsWith("#"))
            hex = hex[1..];

        if (hex.Length == 3)
        {
            if (!TryParseHexNibble(hex[0], out int r)
                || !TryParseHexNibble(hex[1], out int g)
                || !TryParseHexNibble(hex[2], out int b))
                return false;

            color = new ColorModel((byte)(r * 17), (byte)(g * 17), (byte)(b * 17));
            return true;
        }

        if (hex.Length == 4)
        {
            if (!TryParseHexNibble(hex[0], out int r)
                || !TryParseHexNibble(hex[1], out int g)
                || !TryParseHexNibble(hex[2], out int b)
                || !TryParseHexNibble(hex[3], out int a))
                return false;

            color = new ColorModel((byte)(r * 17), (byte)(g * 17), (byte)(b * 17), (byte)(a * 17));
            return true;
        }

        if (hex.Length == 6)
        {
            if (!byte.TryParse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)
                || !byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)
                || !byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
                return false;

            color = new ColorModel(r, g, b);
            return true;
        }

        if (hex.Length == 8)
        {
            if (!byte.TryParse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)
                || !byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)
                || !byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b)
                || !byte.TryParse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a))
                return false;

            color = new ColorModel(r, g, b, a);
            return true;
        }

        return false;
    }

    private static bool TryParseHexNibble(char c, out int value)
    {
        if (c is >= '0' and <= '9')
        {
            value = c - '0';
            return true;
        }

        if (c is >= 'a' and <= 'f')
        {
            value = 10 + (c - 'a');
            return true;
        }

        if (c is >= 'A' and <= 'F')
        {
            value = 10 + (c - 'A');
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryParseFunctional(ReadOnlySpan<char> span, out ColorModel color)
    {
        color = default;

        int openParen = span.IndexOf('(');
        if (openParen <= 1 || span[^1] != ')')
            return false;

        ReadOnlySpan<char> name = span[..openParen].Trim();
        ReadOnlySpan<char> args = span[(openParen + 1)..^1].Trim();
        if (args.IsEmpty)
            return false;

        List<string> tokens = SplitArgs(args);

        if (name.Equals("rgb", StringComparison.OrdinalIgnoreCase)
            || name.Equals("rgba", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseRgbArgs(tokens, out color);
        }

        if (name.Equals("hsl", StringComparison.OrdinalIgnoreCase)
            || name.Equals("hsla", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseHslArgs(tokens, out color);
        }

        if (name.Equals("hsv", StringComparison.OrdinalIgnoreCase)
            || name.Equals("hsb", StringComparison.OrdinalIgnoreCase)
            || name.Equals("hsva", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseHsvArgs(tokens, out color);
        }

        if (name.Equals("cmyk", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseCmykArgs(tokens, out color);
        }

        if (name.Equals("vec4", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseVec4Args(tokens, out color);
        }

        return false;
    }

    private static List<string> SplitArgs(ReadOnlySpan<char> args)
    {
        List<string> result = new(4);
        int i = 0;
        while (i < args.Length)
        {
            while (i < args.Length && (char.IsWhiteSpace(args[i]) || args[i] is ',' or '/'))
                i++;

            if (i >= args.Length)
                break;

            int start = i;
            while (i < args.Length && !char.IsWhiteSpace(args[i]) && args[i] is not (',' or '/'))
                i++;

            result.Add(args[start..i].ToString());
        }

        return result;
    }

    private static bool TryParseRgbArgs(List<string> tokens, out ColorModel color)
    {
        color = default;
        if (tokens.Count is not (3 or 4))
            return false;

        if (!TryParseRgbChannel(tokens[0], out byte r)
            || !TryParseRgbChannel(tokens[1], out byte g)
            || !TryParseRgbChannel(tokens[2], out byte b))
            return false;

        byte a = 255;
        if (tokens.Count == 4 && !TryParseAlpha(tokens[3], out a))
            return false;

        color = new ColorModel(r, g, b, a);
        return true;
    }

    private static bool TryParseHslArgs(List<string> tokens, out ColorModel color)
    {
        color = default;
        if (tokens.Count is not (3 or 4))
            return false;

        if (!TryParseAngle(tokens[0], out double h)
            || !TryParsePercentOrUnit(tokens[1], out double s)
            || !TryParsePercentOrUnit(tokens[2], out double l))
            return false;

        byte a = 255;
        if (tokens.Count == 4 && !TryParseAlpha(tokens[3], out a))
            return false;

        color = ColorModel.FromHsl(h, s, l, a);
        return true;
    }

    private static bool TryParseHsvArgs(List<string> tokens, out ColorModel color)
    {
        color = default;
        if (tokens.Count is not (3 or 4))
            return false;

        if (!TryParseAngle(tokens[0], out double h)
            || !TryParsePercentOrUnit(tokens[1], out double s)
            || !TryParsePercentOrUnit(tokens[2], out double v))
            return false;

        byte a = 255;
        if (tokens.Count == 4 && !TryParseAlpha(tokens[3], out a))
            return false;

        color = ColorModel.FromHsv(h, s, v, a);
        return true;
    }

    private static bool TryParseCmykArgs(List<string> tokens, out ColorModel color)
    {
        color = default;
        if (tokens.Count != 4)
            return false;

        if (!TryParsePercentOrUnit(tokens[0], out double c)
            || !TryParsePercentOrUnit(tokens[1], out double m)
            || !TryParsePercentOrUnit(tokens[2], out double y)
            || !TryParsePercentOrUnit(tokens[3], out double k))
            return false;

        color = ColorModel.FromCmyk(c, m, y, k);
        return true;
    }

    private static bool TryParseVec4Args(List<string> tokens, out ColorModel color)
    {
        color = default;
        if (tokens.Count != 4)
            return false;

        if (!double.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double r)
            || !double.TryParse(tokens[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double g)
            || !double.TryParse(tokens[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double b)
            || !double.TryParse(tokens[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double a))
            return false;

        if (r < 0 || r > 1 || g < 0 || g > 1 || b < 0 || b > 1 || a < 0 || a > 1)
            return false;

        color = new ColorModel(
            (byte)Math.Round(r * 255.0),
            (byte)Math.Round(g * 255.0),
            (byte)Math.Round(b * 255.0),
            (byte)Math.Round(a * 255.0));
        return true;
    }

    private static bool TryParseRgbChannel(string token, out byte channel)
    {
        channel = 0;
        if (token.EndsWith('%'))
        {
            if (!double.TryParse(token.AsSpan(0, token.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct)
                || pct < 0 || pct > 100)
                return false;

            channel = (byte)Math.Round((pct / 100.0) * 255.0, MidpointRounding.AwayFromZero);
            return true;
        }

        if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double val)
            || val < 0 || val > 255)
            return false;

        channel = (byte)Math.Round(val, MidpointRounding.AwayFromZero);
        return true;
    }

    private static bool TryParseAngle(string token, out double degrees)
    {
        degrees = 0;
        ReadOnlySpan<char> s = token.AsSpan();
        if (s.EndsWith("deg", StringComparison.OrdinalIgnoreCase))
            s = s[..^3];
        else if (s.EndsWith("°", StringComparison.Ordinal))
            s = s[..^1];

        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double val)
            || double.IsNaN(val) || double.IsInfinity(val))
            return false;

        degrees = ((val % 360.0) + 360.0) % 360.0;
        return true;
    }

    private static bool TryParsePercentOrUnit(string token, out double unitValue)
    {
        unitValue = 0;
        if (token.EndsWith('%'))
        {
            if (!double.TryParse(token.AsSpan(0, token.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct)
                || pct < 0 || pct > 100)
                return false;

            unitValue = pct / 100.0;
            return true;
        }

        if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double val)
            || val < 0 || val > 100)
            return false;

        unitValue = val > 1.0 ? val / 100.0 : val;
        return true;
    }

    private static bool TryParseAlpha(string token, out byte alpha)
    {
        alpha = 255;
        if (token.EndsWith('%'))
        {
            if (!double.TryParse(token.AsSpan(0, token.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct)
                || pct < 0 || pct > 100)
                return false;

            alpha = (byte)Math.Round((pct / 100.0) * 255.0, MidpointRounding.AwayFromZero);
            return true;
        }

        if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double val)
            || val < 0 || val > 1)
            return false;

        alpha = (byte)Math.Round(val * 255.0, MidpointRounding.AwayFromZero);
        return true;
    }
}

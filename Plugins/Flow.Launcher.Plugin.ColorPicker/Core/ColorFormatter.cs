using System.Globalization;

namespace Flow.Launcher.Plugin.ColorPicker.Core;

public enum ColorFormatType
{
    Hex,
    Rgb,
    Hsl,
    Hsv,
    Cmyk,
    Vec4,
    HexInteger,
    Decimal
}

public readonly record struct ColorFormatOptions(
    bool IncludeHashInHex = true,
    bool UppercaseHex = false);

public static class ColorFormatter
{
    public static readonly ColorFormatType[] AllFormats =
    [
        ColorFormatType.Hex,
        ColorFormatType.Rgb,
        ColorFormatType.Hsl,
        ColorFormatType.Hsv,
        ColorFormatType.Cmyk,
        ColorFormatType.Vec4,
        ColorFormatType.HexInteger,
        ColorFormatType.Decimal
    ];

    public static string GetDisplayName(ColorFormatType format) => format switch
    {
        ColorFormatType.Hex => "HEX",
        ColorFormatType.Rgb => "RGB",
        ColorFormatType.Hsl => "HSL",
        ColorFormatType.Hsv => "HSV",
        ColorFormatType.Cmyk => "CMYK",
        ColorFormatType.Vec4 => "VEC4",
        ColorFormatType.HexInteger => "HEX (0x)",
        ColorFormatType.Decimal => "DEC",
        _ => format.ToString().ToUpperInvariant()
    };

    public static string Format(ColorModel color, ColorFormatType format, ColorFormatOptions options = default)
    {
        return format switch
        {
            ColorFormatType.Hex => FormatHex(color, options),
            ColorFormatType.Rgb => FormatRgb(color),
            ColorFormatType.Hsl => FormatHsl(color),
            ColorFormatType.Hsv => FormatHsv(color),
            ColorFormatType.Cmyk => FormatCmyk(color),
            ColorFormatType.Vec4 => FormatVec4(color),
            ColorFormatType.HexInteger => FormatHexInteger(color, options),
            ColorFormatType.Decimal => color.ToDecimalRgb().ToString(CultureInfo.InvariantCulture),
            _ => FormatHex(color, options)
        };
    }

    public static string FormatHexRaw(ColorModel color, bool uppercase = false)
    {
        string fmt = uppercase ? "X2" : "x2";
        return color.HasAlpha
            ? $"{color.R.ToString(fmt, CultureInfo.InvariantCulture)}{color.G.ToString(fmt, CultureInfo.InvariantCulture)}{color.B.ToString(fmt, CultureInfo.InvariantCulture)}{color.A.ToString(fmt, CultureInfo.InvariantCulture)}"
            : $"{color.R.ToString(fmt, CultureInfo.InvariantCulture)}{color.G.ToString(fmt, CultureInfo.InvariantCulture)}{color.B.ToString(fmt, CultureInfo.InvariantCulture)}";
    }

    private static string FormatHex(ColorModel color, ColorFormatOptions options)
    {
        string raw = FormatHexRaw(color, options.UppercaseHex);
        return options.IncludeHashInHex ? "#" + raw : raw;
    }

    private static string FormatHexInteger(ColorModel color, ColorFormatOptions options)
    {
        string fmt = options.UppercaseHex ? "X2" : "x2";
        return $"0x{color.R.ToString(fmt, CultureInfo.InvariantCulture)}{color.G.ToString(fmt, CultureInfo.InvariantCulture)}{color.B.ToString(fmt, CultureInfo.InvariantCulture)}";
    }

    private static string FormatRgb(ColorModel color)
    {
        if (color.HasAlpha)
        {
            double alpha = Math.Round(color.A / 255.0, 2);
            return string.Create(CultureInfo.InvariantCulture, $"rgba({color.R}, {color.G}, {color.B}, {alpha:0.##})");
        }

        return string.Create(CultureInfo.InvariantCulture, $"rgb({color.R}, {color.G}, {color.B})");
    }

    private static string FormatHsl(ColorModel color)
    {
        var (h, s, l) = color.ToHsl();
        int hDeg = (int)Math.Round(h) % 360;
        int sPct = (int)Math.Round(s * 100.0);
        int lPct = (int)Math.Round(l * 100.0);

        if (color.HasAlpha)
        {
            double alpha = Math.Round(color.A / 255.0, 2);
            return string.Create(CultureInfo.InvariantCulture, $"hsla({hDeg}, {sPct}%, {lPct}%, {alpha:0.##})");
        }

        return string.Create(CultureInfo.InvariantCulture, $"hsl({hDeg}, {sPct}%, {lPct}%)");
    }

    private static string FormatHsv(ColorModel color)
    {
        var (h, s, v) = color.ToHsv();
        int hDeg = (int)Math.Round(h) % 360;
        int sPct = (int)Math.Round(s * 100.0);
        int vPct = (int)Math.Round(v * 100.0);
        return string.Create(CultureInfo.InvariantCulture, $"hsv({hDeg}, {sPct}%, {vPct}%)");
    }

    private static string FormatCmyk(ColorModel color)
    {
        var (c, m, y, k) = color.ToCmyk();
        int cPct = (int)Math.Round(c * 100.0);
        int mPct = (int)Math.Round(m * 100.0);
        int yPct = (int)Math.Round(y * 100.0);
        int kPct = (int)Math.Round(k * 100.0);
        return string.Create(CultureInfo.InvariantCulture, $"cmyk({cPct}%, {mPct}%, {yPct}%, {kPct}%)");
    }

    private static string FormatVec4(ColorModel color)
    {
        double r = color.R / 255.0;
        double g = color.G / 255.0;
        double b = color.B / 255.0;
        double a = color.A / 255.0;
        return string.Create(CultureInfo.InvariantCulture, $"vec4({r:0.00}, {g:0.00}, {b:0.00}, {a:0.00})");
    }
}

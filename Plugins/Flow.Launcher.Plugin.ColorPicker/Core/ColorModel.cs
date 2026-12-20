using System.Windows.Media;

namespace Flow.Launcher.Plugin.ColorPicker.Core;

/// <summary>
/// Represents an immutable sRGB color with optional alpha channel and color-space conversions.
/// </summary>
public readonly record struct ColorModel(byte R, byte G, byte B, byte A = 255)
{
    public bool HasAlpha => A < 255;

    public Color ToMediaColor() => Color.FromArgb(A, R, G, B);

    public Color ToOpaqueMediaColor() => Color.FromRgb(R, G, B);

    public static ColorModel FromMediaColor(Color color) => new(color.R, color.G, color.B, color.A);

    /// <summary>
    /// Converts to HSL where H is [0, 360), S is [0, 1], L is [0, 1].
    /// </summary>
    public (double H, double S, double L) ToHsl()
    {
        double r = R / 255.0;
        double g = G / 255.0;
        double b = B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        double l = (max + min) * 0.5;
        double h = 0;
        double s = 0;

        if (delta > 1e-10)
        {
            s = delta / (1.0 - Math.Abs((2.0 * l) - 1.0));
            s = Math.Clamp(s, 0.0, 1.0);

            if (max == r)
                h = 60.0 * (((g - b) / delta) % 6.0);
            else if (max == g)
                h = 60.0 * (((b - r) / delta) + 2.0);
            else
                h = 60.0 * (((r - g) / delta) + 4.0);

            if (h < 0)
                h += 360.0;
        }

        return (h, s, l);
    }

    /// <summary>
    /// Converts to HSV where H is [0, 360), S is [0, 1], V is [0, 1].
    /// </summary>
    public (double H, double S, double V) ToHsv()
    {
        double r = R / 255.0;
        double g = G / 255.0;
        double b = B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        double v = max;
        double s = max > 1e-10 ? delta / max : 0.0;
        double h = 0;

        if (delta > 1e-10)
        {
            if (max == r)
                h = 60.0 * (((g - b) / delta) % 6.0);
            else if (max == g)
                h = 60.0 * (((b - r) / delta) + 2.0);
            else
                h = 60.0 * (((r - g) / delta) + 4.0);

            if (h < 0)
                h += 360.0;
        }

        return (h, s, v);
    }

    /// <summary>
    /// Converts to CMYK where C, M, Y, K are each in [0, 1].
    /// </summary>
    public (double C, double M, double Y, double K) ToCmyk()
    {
        double r = R / 255.0;
        double g = G / 255.0;
        double b = B / 255.0;

        double k = 1.0 - Math.Max(r, Math.Max(g, b));
        if (k >= 1.0 - 1e-10)
            return (0.0, 0.0, 0.0, 1.0);

        double inv = 1.0 - k;
        double c = (1.0 - r - k) / inv;
        double m = (1.0 - g - k) / inv;
        double y = (1.0 - b - k) / inv;
        return (Math.Clamp(c, 0, 1), Math.Clamp(m, 0, 1), Math.Clamp(y, 0, 1), Math.Clamp(k, 0, 1));
    }

    /// <summary>
    /// Returns the packed 24-bit decimal RGB value (0xRRGGBB).
    /// </summary>
    public uint ToDecimalRgb() => ((uint)R << 16) | ((uint)G << 8) | B;

    /// <summary>
    /// Computes WCAG relative luminance in [0, 1].
    /// </summary>
    public double RelativeLuminance()
    {
        static double Linearize(byte channel)
        {
            double c = channel / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linearize(R)) + (0.7152 * Linearize(G)) + (0.0722 * Linearize(B));
    }

    /// <summary>
    /// Whether dark foreground text provides better contrast over this color.
    /// </summary>
    public bool IsLight => RelativeLuminance() > 0.35;

    /// <summary>
    /// Creates a <see cref="ColorModel"/> from HSV (H in [0, 360], S in [0, 1], V in [0, 1]).
    /// </summary>
    public static ColorModel FromHsv(double h, double s, double v, byte a = 255)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        v = Math.Clamp(v, 0.0, 1.0);

        double c = v * s;
        double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = v - c;

        (double r1, double g1, double b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        return new ColorModel(
            ToByte(r1 + m),
            ToByte(g1 + m),
            ToByte(b1 + m),
            a);
    }

    /// <summary>
    /// Creates a <see cref="ColorModel"/> from HSL (H in [0, 360], S in [0, 1], L in [0, 1]).
    /// </summary>
    public static ColorModel FromHsl(double h, double s, double l, byte a = 255)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        l = Math.Clamp(l, 0.0, 1.0);

        double c = (1.0 - Math.Abs((2.0 * l) - 1.0)) * s;
        double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = l - (c * 0.5);

        (double r1, double g1, double b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        return new ColorModel(
            ToByte(r1 + m),
            ToByte(g1 + m),
            ToByte(b1 + m),
            a);
    }

    /// <summary>
    /// Creates a <see cref="ColorModel"/> from CMYK (each component in [0, 1]).
    /// </summary>
    public static ColorModel FromCmyk(double c, double m, double y, double k, byte a = 255)
    {
        c = Math.Clamp(c, 0.0, 1.0);
        m = Math.Clamp(m, 0.0, 1.0);
        y = Math.Clamp(y, 0.0, 1.0);
        k = Math.Clamp(k, 0.0, 1.0);

        double invK = 1.0 - k;
        return new ColorModel(
            ToByte((1.0 - c) * invK),
            ToByte((1.0 - m) * invK),
            ToByte((1.0 - y) * invK),
            a);
    }

    private static byte ToByte(double value) => (byte)Math.Clamp((int)Math.Round(value * 255.0), 0, 255);
}

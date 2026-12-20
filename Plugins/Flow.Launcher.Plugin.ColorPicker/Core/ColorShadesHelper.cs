namespace Flow.Launcher.Plugin.ColorPicker.Core;

/// <summary>
/// Generates 5 harmonious vertical shades around a selected color (2 lighter, center, 2 darker),
/// matching PowerToys Color Picker's side shade strip.
/// </summary>
public static class ColorShadesHelper
{
    public static ColorModel[] GenerateShades(ColorModel center)
    {
        var (h, s, l) = center.ToHsl();

        // Compute adaptive lighter and darker offsets so shades stay distinct even for very dark/light colors
        double lightRoom = Math.Max(0.0, 1.0 - l);
        double darkRoom = Math.Max(0.0, l);

        double lightStep = lightRoom >= 0.30 ? 0.14 : lightRoom / 2.2;
        double darkStep = darkRoom >= 0.30 ? 0.14 : darkRoom / 2.2;

        ColorModel lighter2 = l >= 0.995
            ? Blend(center, new ColorModel(255, 255, 255, center.A), 0.35)
            : ColorModel.FromHsl(h, s, Math.Min(0.97, l + (lightStep * 2.0)), center.A);

        ColorModel lighter1 = l >= 0.995
            ? Blend(center, new ColorModel(255, 255, 255, center.A), 0.18)
            : ColorModel.FromHsl(h, s, Math.Min(0.92, l + lightStep), center.A);

        ColorModel darker1 = l <= 0.005
            ? Blend(center, new ColorModel(0, 0, 0, center.A), 0.18)
            : ColorModel.FromHsl(h, s, Math.Max(0.05, l - darkStep), center.A);

        ColorModel darker2 = l <= 0.005
            ? Blend(center, new ColorModel(0, 0, 0, center.A), 0.35)
            : ColorModel.FromHsl(h, s, Math.Max(0.02, l - (darkStep * 2.0)), center.A);

        return [lighter2, lighter1, center, darker1, darker2];
    }

    private static ColorModel Blend(ColorModel from, ColorModel to, double t)
    {
        byte r = (byte)Math.Round(from.R + ((to.R - from.R) * t));
        byte g = (byte)Math.Round(from.G + ((to.G - from.G) * t));
        byte b = (byte)Math.Round(from.B + ((to.B - from.B) * t));
        return new ColorModel(r, g, b, from.A);
    }
}

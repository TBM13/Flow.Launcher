using System.Collections.Frozen;

namespace Flow.Launcher.Plugin.ColorPicker.Core;

public readonly record struct NamedColor(string DisplayName, string CssName, ColorModel Color);

/// <summary>
/// Maps RGB colors to human-readable nearest color names and supports reverse lookup by CSS color name.
/// </summary>
public static class ColorNameHelper
{
    public static readonly NamedColor[] Palette =
    [
        new("Alice Blue", "aliceblue", new(240, 248, 255)),
        new("Antique White", "antiquewhite", new(250, 235, 215)),
        new("Aqua", "aqua", new(0, 255, 255)),
        new("Aquamarine", "aquamarine", new(127, 255, 212)),
        new("Azure", "azure", new(240, 255, 255)),
        new("Beige", "beige", new(245, 245, 220)),
        new("Bisque", "bisque", new(255, 228, 196)),
        new("Black", "black", new(0, 0, 0)),
        new("Blanched Almond", "blanchedalmond", new(255, 235, 205)),
        new("Blue", "blue", new(0, 0, 255)),
        new("Blue Violet", "blueviolet", new(138, 43, 226)),
        new("Brown", "brown", new(165, 42, 42)),
        new("Burly Wood", "burlywood", new(222, 184, 135)),
        new("Cadet Blue", "cadetblue", new(95, 158, 160)),
        new("Chartreuse", "chartreuse", new(127, 255, 0)),
        new("Chocolate", "chocolate", new(210, 105, 30)),
        new("Coral", "coral", new(255, 127, 80)),
        new("Cornflower Blue", "cornflowerblue", new(100, 149, 237)),
        new("Cornsilk", "cornsilk", new(255, 248, 220)),
        new("Crimson", "crimson", new(220, 20, 60)),
        new("Cyan", "cyan", new(0, 255, 255)),
        new("Dark Blue", "darkblue", new(0, 0, 139)),
        new("Dark Cyan", "darkcyan", new(0, 139, 139)),
        new("Dark Goldenrod", "darkgoldenrod", new(184, 134, 11)),
        new("Dark Gray", "darkgray", new(169, 169, 169)),
        new("Dark Green", "darkgreen", new(0, 100, 0)),
        new("Dark Khaki", "darkkhaki", new(189, 183, 107)),
        new("Dark Magenta", "darkmagenta", new(139, 0, 139)),
        new("Dark Olive Green", "darkolivegreen", new(85, 107, 47)),
        new("Dark Orange", "darkorange", new(255, 140, 0)),
        new("Dark Orchid", "darkorchid", new(153, 50, 204)),
        new("Dark Red", "darkred", new(139, 0, 0)),
        new("Dark Salmon", "darksalmon", new(233, 150, 122)),
        new("Dark Sea Green", "darkseagreen", new(143, 188, 143)),
        new("Dark Slate Blue", "darkslateblue", new(72, 61, 139)),
        new("Dark Slate Gray", "darkslategray", new(47, 79, 79)),
        new("Dark Turquoise", "darkturquoise", new(0, 206, 209)),
        new("Dark Violet", "darkviolet", new(148, 0, 211)),
        new("Deep Pink", "deeppink", new(255, 20, 147)),
        new("Deep Sky Blue", "deepskyblue", new(0, 191, 255)),
        new("Dim Gray", "dimgray", new(105, 105, 105)),
        new("Dodger Blue", "dodgerblue", new(30, 144, 255)),
        new("Firebrick", "firebrick", new(178, 34, 34)),
        new("Floral White", "floralwhite", new(255, 250, 240)),
        new("Forest Green", "forestgreen", new(34, 139, 34)),
        new("Fuchsia", "fuchsia", new(255, 0, 255)),
        new("Gainsboro", "gainsboro", new(220, 220, 220)),
        new("Ghost White", "ghostwhite", new(248, 248, 255)),
        new("Gold", "gold", new(255, 215, 0)),
        new("Goldenrod", "goldenrod", new(218, 165, 32)),
        new("Gray", "gray", new(128, 128, 128)),
        new("Green", "green", new(0, 128, 0)),
        new("Green Yellow", "greenyellow", new(173, 255, 47)),
        new("Honeydew", "honeydew", new(240, 255, 240)),
        new("Hot Pink", "hotpink", new(255, 105, 180)),
        new("Indian Red", "indianred", new(205, 92, 92)),
        new("Indigo", "indigo", new(75, 0, 130)),
        new("Ivory", "ivory", new(255, 255, 240)),
        new("Khaki", "khaki", new(240, 230, 140)),
        new("Lavender", "lavender", new(230, 230, 250)),
        new("Lavender Blush", "lavenderblush", new(255, 240, 245)),
        new("Lawn Green", "lawngreen", new(124, 252, 0)),
        new("Lemon Chiffon", "lemonchiffon", new(255, 250, 205)),
        new("Light Blue", "lightblue", new(173, 216, 230)),
        new("Light Coral", "lightcoral", new(240, 128, 128)),
        new("Light Cyan", "lightcyan", new(224, 255, 255)),
        new("Light Goldenrod Yellow", "lightgoldenrodyellow", new(250, 250, 210)),
        new("Light Gray", "lightgray", new(211, 211, 211)),
        new("Light Green", "lightgreen", new(144, 238, 144)),
        new("Light Pink", "lightpink", new(255, 182, 193)),
        new("Light Salmon", "lightsalmon", new(255, 160, 122)),
        new("Light Sea Green", "lightseagreen", new(32, 178, 170)),
        new("Light Sky Blue", "lightskyblue", new(135, 206, 250)),
        new("Light Slate Gray", "lightslategray", new(119, 136, 153)),
        new("Light Steel Blue", "lightsteelblue", new(176, 196, 222)),
        new("Light Yellow", "lightyellow", new(255, 255, 224)),
        new("Lime", "lime", new(0, 255, 0)),
        new("Lime Green", "limegreen", new(50, 205, 50)),
        new("Linen", "linen", new(250, 240, 230)),
        new("Magenta", "magenta", new(255, 0, 255)),
        new("Maroon", "maroon", new(128, 0, 0)),
        new("Medium Aquamarine", "mediumaquamarine", new(102, 205, 170)),
        new("Medium Blue", "mediumblue", new(0, 0, 205)),
        new("Medium Orchid", "mediumorchid", new(186, 85, 211)),
        new("Medium Purple", "mediumpurple", new(147, 112, 219)),
        new("Medium Sea Green", "mediumseagreen", new(60, 179, 113)),
        new("Medium Slate Blue", "mediumslateblue", new(123, 104, 238)),
        new("Medium Spring Green", "mediumspringgreen", new(0, 250, 154)),
        new("Medium Turquoise", "mediumturquoise", new(72, 209, 204)),
        new("Medium Violet Red", "mediumvioletred", new(199, 21, 133)),
        new("Midnight Blue", "midnightblue", new(25, 25, 112)),
        new("Mint Cream", "mintcream", new(245, 255, 250)),
        new("Misty Rose", "mistyrose", new(255, 228, 225)),
        new("Moccasin", "moccasin", new(255, 228, 181)),
        new("Navajo White", "navajowhite", new(255, 222, 173)),
        new("Navy", "navy", new(0, 0, 128)),
        new("Old Lace", "oldlace", new(253, 245, 230)),
        new("Olive", "olive", new(128, 128, 0)),
        new("Olive Drab", "olivedrab", new(107, 142, 35)),
        new("Orange", "orange", new(255, 165, 0)),
        new("Orange Red", "orangered", new(255, 69, 0)),
        new("Orchid", "orchid", new(218, 112, 214)),
        new("Pale Goldenrod", "palegoldenrod", new(238, 232, 170)),
        new("Pale Green", "palegreen", new(152, 251, 152)),
        new("Pale Turquoise", "paleturquoise", new(175, 238, 238)),
        new("Pale Violet Red", "palevioletred", new(219, 112, 147)),
        new("Papaya Whip", "papayawhip", new(255, 239, 213)),
        new("Peach Puff", "peachpuff", new(255, 218, 185)),
        new("Peru", "peru", new(205, 133, 63)),
        new("Pink", "pink", new(255, 192, 203)),
        new("Plum", "plum", new(221, 160, 221)),
        new("Powder Blue", "powderblue", new(176, 224, 230)),
        new("Purple", "purple", new(128, 0, 128)),
        new("Rebecca Purple", "rebeccapurple", new(102, 51, 153)),
        new("Red", "red", new(255, 0, 0)),
        new("Rosy Brown", "rosybrown", new(188, 143, 143)),
        new("Royal Blue", "royalblue", new(65, 105, 225)),
        new("Saddle Brown", "saddlebrown", new(139, 69, 19)),
        new("Salmon", "salmon", new(250, 128, 114)),
        new("Sandy Brown", "sandybrown", new(244, 164, 96)),
        new("Sea Green", "seagreen", new(46, 139, 87)),
        new("Seashell", "seashell", new(255, 245, 238)),
        new("Sienna", "sienna", new(160, 82, 45)),
        new("Silver", "silver", new(192, 192, 192)),
        new("Sky Blue", "skyblue", new(135, 206, 235)),
        new("Slate Blue", "slateblue", new(106, 90, 205)),
        new("Slate Gray", "slategray", new(112, 128, 144)),
        new("Snow", "snow", new(255, 250, 250)),
        new("Spring Green", "springgreen", new(0, 255, 127)),
        new("Steel Blue", "steelblue", new(70, 130, 180)),
        new("Tan", "tan", new(210, 180, 140)),
        new("Teal", "teal", new(0, 128, 128)),
        new("Thistle", "thistle", new(216, 191, 216)),
        new("Tomato", "tomato", new(255, 99, 71)),
        new("Turquoise", "turquoise", new(64, 224, 208)),
        new("Violet", "violet", new(238, 130, 238)),
        new("Wheat", "wheat", new(245, 222, 179)),
        new("White", "white", new(255, 255, 255)),
        new("White Smoke", "whitesmoke", new(245, 245, 245)),
        new("Yellow", "yellow", new(255, 255, 0)),
        new("Yellow Green", "yellowgreen", new(154, 205, 50)),
    ];

    private static readonly FrozenDictionary<string, NamedColor> ByNormalizedName = BuildLookup();

    private static FrozenDictionary<string, NamedColor> BuildLookup()
    {
        Dictionary<string, NamedColor> map = new(Palette.Length * 2, StringComparer.OrdinalIgnoreCase);
        foreach (NamedColor entry in Palette)
        {
            map[entry.CssName] = entry;
            map[entry.DisplayName] = entry;
            if (entry.CssName.Contains("gray", StringComparison.Ordinal))
            {
                map[entry.CssName.Replace("gray", "grey", StringComparison.Ordinal)] = entry;
                map[entry.DisplayName.Replace("Gray", "Grey", StringComparison.Ordinal)] = entry;
            }
        }

        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public static bool TryGetByName(string name, out NamedColor namedColor)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            namedColor = default;
            return false;
        }

        string trimmed = name.Trim();
        if (ByNormalizedName.TryGetValue(trimmed, out namedColor))
            return true;

        string collapsed = trimmed.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("_", string.Empty, StringComparison.Ordinal);

        return ByNormalizedName.TryGetValue(collapsed, out namedColor);
    }

    // PowerToys-style HSL bucket naming tables (H, S, L normalized to 0..255).
    // 23 buckets:
    //  0: Coral, 1: Red, 2: Orange, 3: Brown, 4: Tan, 5: Gold, 6: Yellow, 7: Olive Green (brown),
    //  8: Olive Green (green), 9: Lime Green, 10: Green, 11: Bright Green, 12: Teal, 13: Aqua,
    // 14: Turquoise, 15: Pale Blue, 16: Blue, 17: Blue-Gray, 18: Indigo, 19: Purple, 20: Pink,
    // 21: Brown, 22: Red
    private static readonly int[] HueLimitsSat1 = // Sat: 20-75
        [8, 0, 0, 44, 0, 0, 0, 63, 0, 0, 122, 0, 134, 0, 0, 0, 0, 166, 176, 241, 0, 256, 0];

    private static readonly int[] HueLimitsSat2 = // Sat: 75-115
        [0, 10, 0, 32, 46, 0, 0, 0, 61, 0, 106, 0, 136, 144, 0, 0, 0, 158, 166, 241, 0, 0, 256];

    private static readonly int[] HueLimitsSat3 = // Sat: 115-150
        [0, 8, 0, 0, 39, 46, 0, 0, 0, 71, 120, 0, 131, 144, 0, 0, 163, 0, 177, 211, 249, 0, 256];

    private static readonly int[] HueLimitsSat4 = // Sat: 150-240
        [0, 11, 26, 0, 0, 38, 45, 0, 0, 56, 100, 121, 129, 0, 140, 0, 180, 0, 0, 224, 241, 0, 256];

    private static readonly int[] HueLimitsSat5 = // Sat: 240-255
        [0, 13, 27, 0, 0, 36, 45, 0, 0, 59, 118, 0, 127, 136, 142, 0, 185, 0, 0, 216, 239, 0, 256];

    private static readonly int[] LumLimitsLow =
        [130, 100, 115, 100, 100, 100, 110, 75, 100, 90, 100, 100, 100, 100, 80, 100, 100, 100, 100, 100, 100, 100, 100];

    private static readonly int[] LumLimitsHigh =
        [170, 170, 170, 155, 170, 170, 170, 170, 170, 115, 170, 170, 170, 170, 170, 170, 170, 170, 150, 150, 170, 140, 165];

    private static readonly string[] ColorNamesLight =
    [
        "Coral", "Rose", "Light Orange", "Tan", "Tan", "Light Yellow", "Light Yellow", "Tan",
        "Light Green", "Lime", "Light Green", "Light Green", "Aqua", "Sky Blue", "Light Turquoise",
        "Pale Blue", "Light Blue", "Ice Blue", "Periwinkle", "Lavender", "Pink", "Tan", "Rose"
    ];

    private static readonly string[] ColorNamesMid =
    [
        "Coral", "Red", "Orange", "Brown", "Tan", "Gold", "Yellow", "Olive Green",
        "Olive Green", "Green", "Green", "Bright Green", "Teal", "Aqua", "Turquoise",
        "Pale Blue", "Blue", "Blue-Gray", "Indigo", "Purple", "Pink", "Brown", "Red"
    ];

    private static readonly string[] ColorNamesDark =
    [
        "Brown", "Dark Red", "Brown", "Brown", "Brown", "Dark Yellow", "Dark Yellow", "Brown",
        "Dark Green", "Dark Green", "Dark Green", "Dark Green", "Dark Teal", "Dark Teal", "Dark Teal",
        "Dark Blue", "Dark Blue", "Blue-Gray", "Indigo", "Dark Purple", "Plum", "Brown", "Dark Red"
    ];

    /// <summary>
    /// Returns a human-friendly perceptual color name using HSL saturation/hue/luminosity buckets
    /// matching PowerToys' color naming algorithm.
    /// </summary>
    public static string GetNearestColorName(ColorModel color)
    {
        var (h, s, l) = color.ToHsl();

        double hue = (h == 0 ? 0 : h / 360.0) * 255.0;
        double sat = s * 255.0;
        double lum = l * 255.0;

        if (lum > 240)
            return "White";
        if (lum < 20)
            return "Black";

        if (sat <= 20)
        {
            if (lum > 170)
                return "Light Gray";
            if (lum > 100)
                return "Gray";
            return "Dark Gray";
        }

        int[] hueLimits = sat switch
        {
            <= 75 => HueLimitsSat1,
            <= 115 => HueLimitsSat2,
            <= 150 => HueLimitsSat3,
            <= 240 => HueLimitsSat4,
            _ => HueLimitsSat5
        };

        int colorIndex = -1;
        for (int i = 0; i < ColorNamesMid.Length; i++)
        {
            if (hue < hueLimits[i])
            {
                colorIndex = i;
                break;
            }
        }

        if (colorIndex < 0)
            return string.Empty;

        if (lum > LumLimitsHigh[colorIndex])
            return ColorNamesLight[colorIndex];
        if (lum < LumLimitsLow[colorIndex])
            return ColorNamesDark[colorIndex];
        return ColorNamesMid[colorIndex];
    }
}

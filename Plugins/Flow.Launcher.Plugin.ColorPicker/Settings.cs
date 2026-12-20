using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Launcher.Plugin.ColorPicker.Core;

namespace Flow.Launcher.Plugin.ColorPicker;

public partial class Settings : ObservableObject
{
    public const int MaxHistoryCount = 18;

    [ObservableProperty]
    public partial ColorFormatType DefaultCopyFormat { get; set; } = ColorFormatType.Hex;

    [ObservableProperty]
    public partial bool IncludeHashInHex { get; set; } = true;

    [ObservableProperty]
    public partial bool UppercaseHex { get; set; } = false;

    [ObservableProperty]
    public partial bool ShowColorNameInPreview { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowHexFormat { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowRgbFormat { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowHslFormat { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowHsvFormat { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowCmykFormat { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowVec4Format { get; set; } = false;

    [ObservableProperty]
    public partial bool ShowHexIntegerFormat { get; set; } = false;

    [ObservableProperty]
    public partial bool ShowDecimalFormat { get; set; } = false;

    public List<string> ColorHistory { get; set; } = [];

    public ColorFormatOptions GetFormatOptions() => new(IncludeHashInHex, UppercaseHex);

    public IReadOnlyList<ColorFormatType> GetEnabledFormats()
    {
        List<ColorFormatType> formats = new(8);
        if (ShowHexFormat) formats.Add(ColorFormatType.Hex);
        if (ShowRgbFormat) formats.Add(ColorFormatType.Rgb);
        if (ShowHslFormat) formats.Add(ColorFormatType.Hsl);
        if (ShowHsvFormat) formats.Add(ColorFormatType.Hsv);
        if (ShowCmykFormat) formats.Add(ColorFormatType.Cmyk);
        if (ShowVec4Format) formats.Add(ColorFormatType.Vec4);
        if (ShowHexIntegerFormat) formats.Add(ColorFormatType.HexInteger);
        if (ShowDecimalFormat) formats.Add(ColorFormatType.Decimal);

        if (formats.Count == 0)
            formats.Add(ColorFormatType.Hex);

        return formats;
    }

    public void AddToHistory(ColorModel color)
    {
        string canonical = "#" + ColorFormatter.FormatHexRaw(color, uppercase: true);
        ColorHistory.RemoveAll(h => string.Equals(h, canonical, StringComparison.OrdinalIgnoreCase));
        ColorHistory.Insert(0, canonical);

        if (ColorHistory.Count > MaxHistoryCount)
            ColorHistory.RemoveRange(MaxHistoryCount, ColorHistory.Count - MaxHistoryCount);
    }

    public bool RemoveFromHistory(ColorModel color)
    {
        string canonical = "#" + ColorFormatter.FormatHexRaw(color, uppercase: true);
        return ColorHistory.RemoveAll(h => string.Equals(h, canonical, StringComparison.OrdinalIgnoreCase)) > 0;
    }

    public List<ColorModel> GetHistoryColors()
    {
        List<ColorModel> colors = new(ColorHistory.Count);
        foreach (string entry in ColorHistory)
        {
            if (ColorParser.TryParseRelaxed(entry, out ColorModel parsed))
                colors.Add(parsed);
        }

        return colors;
    }
}

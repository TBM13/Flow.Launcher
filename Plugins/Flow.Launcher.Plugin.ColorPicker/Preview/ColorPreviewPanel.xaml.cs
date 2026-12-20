using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Flow.Launcher.Plugin.ColorPicker.Core;

namespace Flow.Launcher.Plugin.ColorPicker.Preview;

public partial class ColorPreviewPanel : UserControl
{
    private sealed record PreviewFormatRow(string Label, string Value);

    private readonly Action<string> _copyToClipboard;
    private readonly Action<string> _changeQuery;

    public ColorPreviewPanel(
        ColorModel color,
        Settings settings,
        Action<string> copyToClipboard,
        Action<string> changeQuery)
    {
        _copyToClipboard = copyToClipboard;
        _changeQuery = changeQuery;

        InitializeComponent();
        Populate(color, settings);
    }

    private void Populate(ColorModel color, Settings settings)
    {
        ColorFormatOptions options = settings.GetFormatOptions();

        SolidColorBrush bannerBrush = new(color.ToMediaColor());
        bannerBrush.Freeze();
        SwatchBanner.Background = bannerBrush;

        SolidColorBrush textBrush = new(color.IsLight
            ? Color.FromRgb(0x14, 0x14, 0x14)
            : Color.FromRgb(0xFF, 0xFF, 0xFF));
        textBrush.Freeze();

        BannerHexText.Foreground = textBrush;
        BannerNameText.Foreground = textBrush;
        BannerHexText.Text = ColorFormatter.Format(color, settings.DefaultCopyFormat, options);
        BannerNameText.Text = ColorNameHelper.GetNearestColorName(color);

        ColorModel[] shades = ColorShadesHelper.GenerateShades(color);
        ShadeStripGrid.Children.Clear();
        for (int i = 0; i < shades.Length; i++)
        {
            ColorModel shade = shades[i];
            bool isCurrent = i == 2;
            string shadeQueryHex = ColorFormatter.Format(
                shade,
                ColorFormatType.Hex,
                new ColorFormatOptions(IncludeHashInHex: true, UppercaseHex: settings.UppercaseHex));

            SolidColorBrush shadeBrush = new(shade.ToOpaqueMediaColor());
            shadeBrush.Freeze();

            Border cell = new()
            {
                Background = shadeBrush,
                Cursor = isCurrent ? Cursors.Arrow : Cursors.Hand,
                ToolTip = isCurrent ? shadeQueryHex : $"{shadeQueryHex} — Click to preview"
            };

            if (!isCurrent)
            {
                cell.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    _changeQuery(shadeQueryHex);
                };
            }

            ShadeStripGrid.Children.Add(cell);
        }

        IReadOnlyList<ColorFormatType> enabled = settings.GetEnabledFormats();
        List<PreviewFormatRow> rows = new(enabled.Count);
        foreach (ColorFormatType format in enabled)
        {
            rows.Add(new PreviewFormatRow(
                ColorFormatter.GetDisplayName(format),
                ColorFormatter.Format(color, format, options)));
        }

        FormatsItemsControl.ItemsSource = rows;
    }

    private void FormatRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string value })
            _copyToClipboard(value);
    }
}

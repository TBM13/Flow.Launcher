using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Launcher.Plugin.ColorPicker.Core;

namespace Flow.Launcher.Plugin.ColorPicker.UI;

public partial class ColorHistoryItem : ObservableObject
{
    public ColorModel Color { get; }
    public SolidColorBrush FillBrush { get; }
    public SolidColorBrush OutlineBrush { get; }
    public string ToolTip { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public ColorHistoryItem(ColorModel color, string formattedValue, bool isSelected)
    {
        Color = color;
        FillBrush = new SolidColorBrush(color.ToOpaqueMediaColor());
        FillBrush.Freeze();
        OutlineBrush = new SolidColorBrush(color.IsLight
            ? System.Windows.Media.Color.FromArgb(90, 0, 0, 0)
            : System.Windows.Media.Color.FromArgb(90, 255, 255, 255));
        OutlineBrush.Freeze();
        ToolTip = $"{formattedValue} — {ColorNameHelper.GetNearestColorName(color)}";
        IsSelected = isSelected;
    }
}

public sealed class ColorShadeItem
{
    public ColorModel Color { get; }
    public bool IsCenter { get; }
    public SolidColorBrush FillBrush { get; }
    public SolidColorBrush ForegroundBrush { get; }
    public string ToolTip { get; }

    public ColorShadeItem(ColorModel color, bool isCenter, ColorFormatOptions options)
    {
        Color = color;
        IsCenter = isCenter;
        FillBrush = new SolidColorBrush(color.ToOpaqueMediaColor());
        FillBrush.Freeze();
        ForegroundBrush = new SolidColorBrush(color.IsLight
            ? System.Windows.Media.Color.FromArgb(180, 0, 0, 0)
            : System.Windows.Media.Color.FromArgb(200, 255, 255, 255));
        ForegroundBrush.Freeze();

        string hex = ColorFormatter.Format(color, ColorFormatType.Hex, options);
        ToolTip = isCenter
            ? $"{hex} — Click to fine-tune color"
            : $"{hex} — Click to select shade";
    }
}

public partial class ColorFormatItem : ObservableObject
{
    public ColorFormatType Format { get; }
    public string Label { get; }

    [ObservableProperty]
    public partial string Value { get; set; }

    [ObservableProperty]
    public partial bool IsCopied { get; set; }

    public ColorFormatItem(ColorFormatType format, string value)
    {
        Format = format;
        Label = ColorFormatter.GetDisplayName(format);
        Value = value;
    }
}

public partial class ColorEditorViewModel : ObservableObject
{
    public const int HistoryPageSize = 6;

    private readonly Settings _settings;
    private readonly Action<string> _copyToClipboard;
    private readonly Action _saveSettings;
    private readonly Dictionary<ColorFormatType, CancellationTokenSource> _copyFeedbackTokens = [];
    private List<ColorHistoryItem> _allHistoryItems = [];

    private bool _isUpdatingFineTune;

    [ObservableProperty]
    public partial ColorModel SelectedColor { get; private set; }

    [ObservableProperty]
    public partial string SelectedColorName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial ColorShadeItem? ShadeLighter2 { get; private set; }

    [ObservableProperty]
    public partial ColorShadeItem? ShadeLighter1 { get; private set; }

    [ObservableProperty]
    public partial ColorShadeItem? ShadeCenter { get; private set; }

    [ObservableProperty]
    public partial ColorShadeItem? ShadeDarker1 { get; private set; }

    [ObservableProperty]
    public partial ColorShadeItem? ShadeDarker2 { get; private set; }

    [ObservableProperty]
    public partial bool IsFineTuneOpen { get; set; }

    [ObservableProperty]
    public partial double EditHue { get; set; }

    [ObservableProperty]
    public partial double EditSaturation { get; set; }

    [ObservableProperty]
    public partial double EditValue { get; set; }

    [ObservableProperty]
    public partial string EditRText { get; set; } = "0";

    [ObservableProperty]
    public partial string EditGText { get; set; } = "0";

    [ObservableProperty]
    public partial string EditBText { get; set; } = "0";

    [ObservableProperty]
    public partial string EditHexText { get; set; } = "000000";

    [ObservableProperty]
    public partial SolidColorBrush EditPreviewBrush { get; private set; } = new(Colors.Black);

    [ObservableProperty]
    public partial Color SaturationStartColor { get; private set; } = Colors.Gray;

    [ObservableProperty]
    public partial Color SaturationEndColor { get; private set; } = Colors.Red;

    [ObservableProperty]
    public partial Color ValueEndColor { get; private set; } = Colors.Red;

    public ObservableCollection<ColorHistoryItem> HistoryItems { get; } = [];
    public ObservableCollection<ColorFormatItem> FormatItems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoPrevHistoryPage))]
    [NotifyPropertyChangedFor(nameof(CanGoNextHistoryPage))]
    [NotifyPropertyChangedFor(nameof(PrevHistoryPageToolTip))]
    [NotifyPropertyChangedFor(nameof(NextHistoryPageToolTip))]
    public partial int HistoryPageIndex { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoPrevHistoryPage))]
    [NotifyPropertyChangedFor(nameof(CanGoNextHistoryPage))]
    [NotifyPropertyChangedFor(nameof(PrevHistoryPageToolTip))]
    [NotifyPropertyChangedFor(nameof(NextHistoryPageToolTip))]
    public partial int HistoryPageCount { get; private set; } = 1;

    public bool CanGoPrevHistoryPage => HistoryPageIndex > 0;
    public bool CanGoNextHistoryPage => HistoryPageIndex + 1 < HistoryPageCount;

    public string PrevHistoryPageToolTip => HistoryPageCount > 1
        ? $"Previous page ({HistoryPageIndex + 1}/{HistoryPageCount})"
        : "Previous page";

    public string NextHistoryPageToolTip => HistoryPageCount > 1
        ? $"Next page ({HistoryPageIndex + 1}/{HistoryPageCount})"
        : "Next page";

    public ColorEditorViewModel(Settings settings, Action<string> copyToClipboard, Action saveSettings)
    {
        _settings = settings;
        _copyToClipboard = copyToClipboard;
        _saveSettings = saveSettings;
    }

    public void SelectColor(ColorModel color, bool addToHistory = true)
    {
        SelectedColor = color;
        SelectedColorName = ColorNameHelper.GetNearestColorName(color);

        if (addToHistory)
        {
            _settings.AddToHistory(color);
            _saveSettings();
            HistoryPageIndex = 0;
        }

        RebuildHistory();
        RebuildShades();
        RebuildFormats();
    }

    public void RefreshSettingsDrivenViews()
    {
        RebuildHistory();
        RebuildShades();
        RebuildFormats();
    }

    public void SelectHistoryItem(ColorHistoryItem item)
    {
        IsFineTuneOpen = false;
        SelectColor(item.Color, addToHistory: false);
    }

    public void RemoveHistoryItem(ColorHistoryItem item)
    {
        if (!_settings.RemoveFromHistory(item.Color))
            return;

        _saveSettings();
        RebuildHistory();
    }

    public void PreviousHistoryPage()
    {
        if (!CanGoPrevHistoryPage)
            return;

        HistoryPageIndex--;
        ApplyHistoryPage();
    }

    public void NextHistoryPage()
    {
        if (!CanGoNextHistoryPage)
            return;

        HistoryPageIndex++;
        ApplyHistoryPage();
    }

    public void SelectShade(ColorShadeItem? shade)
    {
        if (shade is null)
            return;

        if (shade.IsCenter)
        {
            OpenFineTune();
        }
        else
        {
            SelectColor(shade.Color, addToHistory: true);
        }
    }

    public void OpenFineTune()
    {
        _isUpdatingFineTune = true;
        try
        {
            var (h, s, v) = SelectedColor.ToHsv();
            EditHue = Math.Round(h, 2);
            EditSaturation = Math.Round(s * 100.0, 2);
            EditValue = Math.Round(v * 100.0, 2);
            SyncFineTuneTextFieldsFromColor(SelectedColor, updateHex: true);
            UpdateFineTuneGradients(SelectedColor);
        }
        finally
        {
            _isUpdatingFineTune = false;
        }

        IsFineTuneOpen = true;
    }

    public void CancelFineTune()
    {
        IsFineTuneOpen = false;
    }

    public void CommitFineTune()
    {
        ColorModel tuned = ColorModel.FromHsv(EditHue, EditSaturation / 100.0, EditValue / 100.0, SelectedColor.A);
        IsFineTuneOpen = false;
        SelectColor(tuned, addToHistory: true);
    }

    public async void CopyFormat(ColorFormatItem item)
    {
        _copyToClipboard(item.Value);

        if (_copyFeedbackTokens.TryGetValue(item.Format, out CancellationTokenSource? prev))
        {
            prev.Cancel();
            prev.Dispose();
        }

        CancellationTokenSource cts = new();
        _copyFeedbackTokens[item.Format] = cts;
        item.IsCopied = true;

        try
        {
            await Task.Delay(1200, cts.Token);
            item.IsCopied = false;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_copyFeedbackTokens.TryGetValue(item.Format, out CancellationTokenSource? current)
                && ReferenceEquals(current, cts))
            {
                _copyFeedbackTokens.Remove(item.Format);
            }
            cts.Dispose();
        }
    }

    partial void OnEditHueChanged(double value) => HandleHsvSliderChanged();
    partial void OnEditSaturationChanged(double value) => HandleHsvSliderChanged();
    partial void OnEditValueChanged(double value) => HandleHsvSliderChanged();

    partial void OnEditRTextChanged(string value) => HandleRgbTextChanged();
    partial void OnEditGTextChanged(string value) => HandleRgbTextChanged();
    partial void OnEditBTextChanged(string value) => HandleRgbTextChanged();

    partial void OnEditHexTextChanged(string value) => HandleHexTextChanged();

    private void HandleHsvSliderChanged()
    {
        if (_isUpdatingFineTune)
            return;

        _isUpdatingFineTune = true;
        try
        {
            ColorModel color = ColorModel.FromHsv(EditHue, EditSaturation / 100.0, EditValue / 100.0, SelectedColor.A);
            SyncFineTuneTextFieldsFromColor(color, updateHex: true);
            UpdateFineTuneGradients(color);
        }
        finally
        {
            _isUpdatingFineTune = false;
        }
    }

    private void HandleRgbTextChanged()
    {
        if (_isUpdatingFineTune)
            return;

        if (!byte.TryParse(EditRText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte r)
            || !byte.TryParse(EditGText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte g)
            || !byte.TryParse(EditBText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte b))
        {
            return;
        }

        _isUpdatingFineTune = true;
        try
        {
            ColorModel color = new(r, g, b, SelectedColor.A);
            var (h, s, v) = color.ToHsv();
            if (s > 1e-4 && v > 1e-4)
                EditHue = Math.Round(h, 2);
            EditSaturation = Math.Round(s * 100.0, 2);
            EditValue = Math.Round(v * 100.0, 2);
            EditHexText = ColorFormatter.FormatHexRaw(color, _settings.UppercaseHex);
            UpdateFineTuneGradients(color);
        }
        finally
        {
            _isUpdatingFineTune = false;
        }
    }

    private void HandleHexTextChanged()
    {
        if (_isUpdatingFineTune)
            return;

        string text = EditHexText.Trim();
        if (text.StartsWith('#'))
            text = text[1..];

        if (text.Length is not (6 or 8) || !ColorParser.TryParseHex(text, out ColorModel color))
            return;

        _isUpdatingFineTune = true;
        try
        {
            var (h, s, v) = color.ToHsv();
            if (s > 1e-4 && v > 1e-4)
                EditHue = Math.Round(h, 2);
            EditSaturation = Math.Round(s * 100.0, 2);
            EditValue = Math.Round(v * 100.0, 2);
            SyncFineTuneTextFieldsFromColor(color, updateHex: false);
            UpdateFineTuneGradients(color);
        }
        finally
        {
            _isUpdatingFineTune = false;
        }
    }

    private void SyncFineTuneTextFieldsFromColor(ColorModel color, bool updateHex)
    {
        EditRText = color.R.ToString(CultureInfo.InvariantCulture);
        EditGText = color.G.ToString(CultureInfo.InvariantCulture);
        EditBText = color.B.ToString(CultureInfo.InvariantCulture);
        if (updateHex)
            EditHexText = ColorFormatter.FormatHexRaw(color, _settings.UppercaseHex);
    }

    private void UpdateFineTuneGradients(ColorModel previewColor)
    {
        SolidColorBrush preview = new(previewColor.ToOpaqueMediaColor());
        preview.Freeze();
        EditPreviewBrush = preview;

        SaturationStartColor = ColorModel.FromHsv(EditHue, 0.0, EditValue / 100.0).ToOpaqueMediaColor();
        SaturationEndColor = ColorModel.FromHsv(EditHue, 1.0, EditValue / 100.0).ToOpaqueMediaColor();
        ValueEndColor = ColorModel.FromHsv(EditHue, EditSaturation / 100.0, 1.0).ToOpaqueMediaColor();
    }

    private void RebuildHistory()
    {
        List<ColorModel> colors = _settings.GetHistoryColors();
        ColorFormatOptions options = _settings.GetFormatOptions();
        _allHistoryItems = new List<ColorHistoryItem>(colors.Count);

        foreach (ColorModel color in colors)
        {
            bool isSelected = color.R == SelectedColor.R
                && color.G == SelectedColor.G
                && color.B == SelectedColor.B
                && color.A == SelectedColor.A;
            string formatted = ColorFormatter.Format(color, _settings.DefaultCopyFormat, options);
            _allHistoryItems.Add(new ColorHistoryItem(color, formatted, isSelected));
        }

        HistoryPageCount = Math.Max(1, (int)Math.Ceiling(_allHistoryItems.Count / (double)HistoryPageSize));
        if (HistoryPageIndex >= HistoryPageCount)
            HistoryPageIndex = HistoryPageCount - 1;
        else if (HistoryPageIndex < 0)
            HistoryPageIndex = 0;

        ApplyHistoryPage();
    }

    private void ApplyHistoryPage()
    {
        HistoryItems.Clear();
        int start = HistoryPageIndex * HistoryPageSize;
        int end = Math.Min(start + HistoryPageSize, _allHistoryItems.Count);
        for (int i = start; i < end; i++)
            HistoryItems.Add(_allHistoryItems[i]);
    }

    private void RebuildShades()
    {
        ColorFormatOptions options = _settings.GetFormatOptions();
        ColorModel[] shades = ColorShadesHelper.GenerateShades(SelectedColor);
        ShadeLighter2 = new ColorShadeItem(shades[0], isCenter: false, options);
        ShadeLighter1 = new ColorShadeItem(shades[1], isCenter: false, options);
        ShadeCenter = new ColorShadeItem(shades[2], isCenter: true, options);
        ShadeDarker1 = new ColorShadeItem(shades[3], isCenter: false, options);
        ShadeDarker2 = new ColorShadeItem(shades[4], isCenter: false, options);
    }

    private void RebuildFormats()
    {
        IReadOnlyList<ColorFormatType> enabled = _settings.GetEnabledFormats();
        ColorFormatOptions options = _settings.GetFormatOptions();

        if (FormatItems.Count == enabled.Count
            && FormatItems.Select(f => f.Format).SequenceEqual(enabled))
        {
            for (int i = 0; i < enabled.Count; i++)
                FormatItems[i].Value = ColorFormatter.Format(SelectedColor, enabled[i], options);
            return;
        }

        FormatItems.Clear();
        foreach (ColorFormatType format in enabled)
        {
            FormatItems.Add(new ColorFormatItem(format, ColorFormatter.Format(SelectedColor, format, options)));
        }
    }
}

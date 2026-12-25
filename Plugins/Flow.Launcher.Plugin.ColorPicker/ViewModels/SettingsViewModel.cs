using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Launcher.Plugin.ColorPicker.Core;

namespace Flow.Launcher.Plugin.ColorPicker.ViewModels;

public readonly record struct FormatOption(ColorFormatType Format, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly Action _saveSettings;
    private readonly Action _onSettingsChanged;

    public Settings Settings { get; }

    public IReadOnlyList<FormatOption> AvailableFormats { get; } =
        [.. ColorFormatter.AllFormats.Select(f => new FormatOption(f, ColorFormatter.GetDisplayName(f)))];

    public FormatOption SelectedDefaultFormat
    {
        get => AvailableFormats.FirstOrDefault(o => o.Format == Settings.DefaultCopyFormat);
        set
        {
            if (Settings.DefaultCopyFormat != value.Format)
            {
                Settings.DefaultCopyFormat = value.Format;
                OnPropertyChanged();
            }
        }
    }

    public string HistorySummary => Settings.ColorHistory.Count switch
    {
        0 => "No saved colors in history",
        1 => "1 saved color in history",
        int count => $"{count} saved colors in history"
    };

    public bool HasHistory => Settings.ColorHistory.Count > 0;

    public SettingsViewModel(Settings settings, Action saveSettings, Action onSettingsChanged)
    {
        Settings = settings;
        _saveSettings = saveSettings;
        _onSettingsChanged = onSettingsChanged;

        Settings.PropertyChanged += OnSettingsPropertyChanged;
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        _saveSettings();
        _onSettingsChanged();
    }

    public void Detach()
    {
        Settings.PropertyChanged -= OnSettingsPropertyChanged;
    }

    public void ClearHistory()
    {
        if (Settings.ColorHistory.Count == 0)
            return;

        Settings.ColorHistory.Clear();
        _saveSettings();
        _onSettingsChanged();
        OnPropertyChanged(nameof(HistorySummary));
        OnPropertyChanged(nameof(HasHistory));
    }
}

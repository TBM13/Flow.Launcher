using System.ComponentModel;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PowerLauncher.Plugin.Explorer.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    public Settings Settings { get; }

    public SettingsViewModel(Settings settings)
    {
        Settings = settings;
        Settings.PropertyChanged += OnSettingsPropertyChanged;
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Settings.ShowCreatedDateInPreviewPanel):
            case nameof(Settings.ShowModifiedDateInPreviewPanel):
                OnPropertyChanged(nameof(ShowPreviewPanelDateTimeChoices));
                OnPropertyChanged(nameof(PreviewPanelDateTimeChoicesVisibility));
                break;

            case nameof(Settings.PreviewPanelDateFormat):
                OnPropertyChanged(nameof(PreviewPanelDateFormatDemo));
                break;
            case nameof(Settings.PreviewPanelTimeFormat):
                OnPropertyChanged(nameof(PreviewPanelTimeFormatDemo));
                break;
        }
    }

    public void Detach()
    {
        Settings.PropertyChanged -= OnSettingsPropertyChanged;
    }

    #region Preview Panel
    public string PreviewPanelDateFormatDemo
        => DateTime.Now.ToString(Settings.PreviewPanelDateFormat, CultureInfo.CurrentCulture);
    public string PreviewPanelTimeFormatDemo
        => DateTime.Now.ToString(Settings.PreviewPanelTimeFormat, CultureInfo.CurrentCulture);

    public bool ShowPreviewPanelDateTimeChoices
        => Settings.ShowCreatedDateInPreviewPanel || Settings.ShowModifiedDateInPreviewPanel;

    public Visibility PreviewPanelDateTimeChoicesVisibility
        => ShowPreviewPanelDateTimeChoices ? Visibility.Visible : Visibility.Collapsed;

    private static readonly string[] _timeFormatList =
    [
        "h:mm",
        "hh:mm",
        "H:mm",
        "HH:mm",
        "tt h:mm",
        "tt hh:mm",
        "h:mm tt",
        "hh:mm tt",
        "hh:mm:ss tt",
        "HH:mm:ss"
    ];

    private static readonly string[] _dateFormatList =
    [
        "dd/MM/yyyy",
        "dd/MM/yyyy ddd",
        "dd/MM/yyyy, dddd",
        "dd-MM-yyyy",
        "dd-MM-yyyy ddd",
        "dd-MM-yyyy, dddd",
        "dd.MM.yyyy",
        "dd.MM.yyyy ddd",
        "dd.MM.yyyy, dddd",
        "MM/dd/yyyy",
        "MM/dd/yyyy ddd",
        "MM/dd/yyyy, dddd",
        "yyyy-MM-dd",
        "yyyy-MM-dd ddd",
        "yyyy-MM-dd, dddd",
        "dd/MMM/yyyy",
        "dd/MMM/yyyy ddd",
        "dd/MMM/yyyy, dddd",
        "dd-MMM-yyyy",
        "dd-MMM-yyyy ddd",
        "dd-MMM-yyyy, dddd",
        "dd.MMM.yyyy",
        "dd.MMM.yyyy ddd",
        "dd.MMM.yyyy, dddd",
        "MMM/dd/yyyy",
        "MMM/dd/yyyy ddd",
        "MMM/dd/yyyy, dddd",
        "yyyy-MMM-dd",
        "yyyy-MMM-dd ddd",
        "yyyy-MMM-dd, dddd",
    ];

    public IReadOnlyList<string> TimeFormatList => _timeFormatList;

    public IReadOnlyList<string> DateFormatList => _dateFormatList;
    #endregion
}

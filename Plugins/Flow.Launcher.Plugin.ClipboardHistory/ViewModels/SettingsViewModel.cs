using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Launcher.Plugin.ClipboardHistory.Core;

namespace Flow.Launcher.Plugin.ClipboardHistory.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ClipboardHistoryStore _store;
    private readonly Action _saveSettings;

    public Settings Settings { get; }

    public IReadOnlyList<int> HistoryLimitOptions { get; } = [25, 50, 100, 200, 500];

    public int SelectedHistoryLimit
    {
        get => Settings.MaxHistoryCount;
        set
        {
            if (Settings.MaxHistoryCount == value)
                return;

            Settings.MaxHistoryCount = value;
            OnPropertyChanged();
        }
    }

    public SettingsViewModel(Settings settings, ClipboardHistoryStore store, Action saveSettings)
    {
        Settings = settings;
        _store = store;
        _saveSettings = saveSettings;

        Settings.PropertyChanged += OnSettingsPropertyChanged;
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Settings.MaxHistoryCount))
        {
            _store.SetMaxItems(Settings.MaxHistoryCount);
            OnPropertyChanged(nameof(SelectedHistoryLimit));
        }

        _saveSettings();
    }

    public void Detach()
    {
        Settings.PropertyChanged -= OnSettingsPropertyChanged;
    }
}

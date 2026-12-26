using CommunityToolkit.Mvvm.ComponentModel;

namespace Flow.Launcher.Plugin.ClipboardHistory;

public partial class Settings : ObservableObject
{
    public const int DefaultMaxHistoryCount = 100;
    public const int MinHistoryCount = 10;
    public const int MaxHistoryCountLimit = 500;

    /// <summary>
    /// When enabled, selecting an entry copies it and immediately simulates Ctrl+V into the previous window.
    /// </summary>
    [ObservableProperty]
    public partial bool AutoPaste { get; set; } = true;

    /// <summary>
    /// Maximum number of unpinned clipboard entries kept in memory.
    /// </summary>
    public int MaxHistoryCount
    {
        get => field;
        set
        {
            int clamped = Math.Clamp(value, MinHistoryCount, MaxHistoryCountLimit);
            if (field == clamped)
                return;

            field = clamped;
            OnPropertyChanged();
        }
    } = DefaultMaxHistoryCount;
}

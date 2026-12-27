using CommunityToolkit.Mvvm.ComponentModel;

namespace PowerLauncher.Plugin.WindowsDevices.Settings;

public partial class Settings : ObservableObject
{
    [ObservableProperty]
    public partial bool ShowHiddenDevices { get; set; } = false;
}

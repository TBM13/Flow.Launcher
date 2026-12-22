using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Tests.TestUtilities;

internal sealed partial class FakeSettingsAPI : ObservableObject, ISettingsAPI
{
    public int SaveCount { get; private set; }

    public void Save() => SaveCount++;

    [ObservableProperty]
    public partial bool StartOnSystemStartup { get; set; }

    [ObservableProperty]
    public partial bool ShowTaskbarWhenOpened { get; set; }

    [ObservableProperty]
    public partial DisplayType Display { get; set; } = DisplayType.Cursor;

    [ObservableProperty]
    public partial int DisplayNumber { get; set; } = 1;

    [ObservableProperty]
    public partial double LastDisplayWidth { get; set; }

    [ObservableProperty]
    public partial double LastDisplayHeight { get; set; }

    [ObservableProperty]
    public partial DisplayPosition DisplayPosition { get; set; } = DisplayPosition.Center;

    [ObservableProperty]
    public partial double CustomDisplayPositionLeft { get; set; }

    [ObservableProperty]
    public partial double CustomDisplayPositionTop { get; set; }

    [ObservableProperty]
    public partial bool HideOnLostFocus { get; set; } = true;

    [ObservableProperty]
    public partial string HomeQueryPluginID { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool AlwaysPreview { get; set; }

    [ObservableProperty]
    public partial SearchPrecision QuerySearchPrecision { get; set; } = SearchPrecision.Regular;

    [ObservableProperty]
    public partial LastQueryMode LastQueryMode { get; set; } = LastQueryMode.Empty;

    [ObservableProperty]
    public partial ColorScheme ColorScheme { get; set; } = ColorScheme.System;

    [ObservableProperty]
    public partial int MaxResultsToShow { get; set; } = 5;

    [ObservableProperty]
    public partial double WindowWidth { get; set; } = 785;

    [ObservableProperty]
    public partial double SettingWindowWidth { get; set; } = 1000;

    [ObservableProperty]
    public partial double SettingWindowHeight { get; set; } = 700;

    [ObservableProperty]
    public partial bool SettingWindowMaximized { get; set; }

    [ObservableProperty]
    public partial bool IgnoreHotkeysOnFullscreen { get; set; }

    public Dictionary<string, string> Hotkeys { get; } = [];

    public PluginsSettings PluginSettings { get; } = new();
}

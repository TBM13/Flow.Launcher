using System.ComponentModel;
using Flow.Launcher.Core.UserSettings;

namespace Flow.Launcher.Core.Settings;

public enum LastQueryMode
{
    [Description("Select last query")]
    Selected,
    [Description("Clear last query")]
    Empty,
    [Description("Preserve last query")]
    Preserved,
    [Description("Preserve last action keyword")]
    ActionKeywordPreserved,
    [Description("Select last action keyword")]
    ActionKeywordSelected
}

public enum ColorScheme
{
    [Description("System default")]
    System,
    [Description("Light")]
    Light,
    [Description("Dark")]
    Dark
}

public enum DisplayType
{
    [Description("Remember last display")]
    RememberLastDisplay,
    [Description("Display with mouse cursor")]
    Cursor,
    [Description("Display with focused window")]
    Focus,
    [Description("Primary display")]
    Primary,
    [Description("Custom display")]
    Custom
}

public enum DisplayPosition
{
    [Description("Center")]
    Center,
    [Description("Top center")]
    CenterTop,
    [Description("Top left")]
    LeftTop,
    [Description("Top right")]
    RightTop,
    [Description("Custom position")]
    Custom
}

/// <summary>
/// Contains methods and properties for managing Flow Launcher's settings.
/// </summary>
public interface ISettingsAPI : INotifyPropertyChanged, INotifyPropertyChanging
{
    void Save();

    #region General
    /// <summary>
    /// Indicates whether Flow Launcher should start automatically on system startup.
    /// </summary>
    bool StartOnSystemStartup { get; set; }

    /// <summary>
    /// Indicates whether the Windows taskbar should be shown when Flow Launcher is shown.
    /// </summary>
    /// <remarks>Only has an effect when the taskbar is configured to auto-hide.</remarks>
    bool ShowTaskbarWhenOpened { get; set; }

    #region Display
    /// <summary>
    /// Indicates which display Flow Launcher should be shown on.
    /// </summary>
    DisplayType Display { get; set; }
    /// <summary>
    /// The number of the display where Flow Launcher should be shown when 
    /// <see cref="Display"/> is set to <see cref="DisplayType.Custom"/>.
    /// </summary>
    int DisplayNumber { get; set; }
    /// <summary>
    /// Used to remember the last display Flow Launcher was shown on when 
    /// <see cref="Display"/> is set to <see cref="DisplayType.RememberLastDisplay"/>.
    /// </summary>
    double LastDisplayWidth { get; set; }
    /// <summary>
    /// Used to remember the last display Flow Launcher was shown on when 
    /// <see cref="Display"/> is set to <see cref="DisplayType.RememberLastDisplay"/>.
    /// </summary>
    double LastDisplayHeight { get; set; }

    /// <summary>
    /// Indicates where on the display Flow Launcher should be shown.
    /// </summary>
    DisplayPosition DisplayPosition { get; set; }
    /// <summary>
    /// The custom position of Flow Launcher on the screen when 
    /// <see cref="DisplayPosition"/> is set to <see cref="DisplayPosition.Custom"/>.
    /// </summary>
    double CustomDisplayPositionLeft { get; set; }
    /// <summary>
    /// The custom position of Flow Launcher on the screen when 
    /// <see cref="DisplayPosition"/> is set to <see cref="DisplayPosition.Custom"/>.
    /// </summary>
    double CustomDisplayPositionTop { get; set; }

    /// <summary>
    /// Indicates whether Flow Launcher should hide when it loses focus.
    /// </summary>
    bool HideOnLostFocus { get; set; }
    #endregion

    #region Query & Results
    /// <summary>
    /// Plugin ID to query when the search bar is empty, or empty string to disable home queries.
    /// </summary>
    string HomeQueryPluginID { get; set; }
    /// <summary>
    /// Indicates whether the preview panel is automatically shown.
    /// </summary>
    bool AlwaysPreview { get; set; }

    /// <summary>
    /// Indicates what should happen to the last query and its results when Flow Launcher is shown.
    /// </summary>
    LastQueryMode LastQueryMode { get; set; }
    #endregion
    #endregion

    #region Appearance
    /// <summary>
    /// Indicates the color scheme of Flow Launcher.
    /// </summary>
    ColorScheme ColorScheme { get; set; }

    /// <summary>
    /// Determines the height of the Flow Launcher window based on the number of results that should be shown.
    /// </summary>
    int MaxResultsToShow { get; set; }

    /// <summary>
    /// The current width of the Flow Launcher window.
    /// </summary>
    double WindowWidth { get; set; }

    double SettingWindowWidth { get; set; }
    double SettingWindowHeight { get; set; }
    bool SettingWindowMaximized { get; set; }
    #endregion

    #region Hotkeys
    /// <summary>
    /// Indicates whether Flow Launcher should ignore global hotkeys when a fullscreen application is active.
    /// </summary>
    bool IgnoreHotkeysOnFullscreen { get; set; }

    Dictionary<string, string> Hotkeys { get; }
    #endregion

    PluginsSettings PluginSettings { get; }
}

using System.Windows;

namespace Flow.Launcher.PluginSDK;

/// <summary>
/// Context provided when invoking a <see cref="Result"/>'s action or hotkey.
/// </summary>
public record ActionContext
{
    /// <summary>
    /// The physical screen coordinates associated with this invocation:
    /// the mouse click position when triggered by right-clicking a result,
    /// or the result's center point when triggered via keyboard.
    /// <para/>
    /// Useful to position a popup, such as a native shell context menu.
    /// </summary>
    public required Point ResultPosition { get; init; }

    /// <summary>
    /// <see langword="true"/> when the user requested the extended context menu
    /// (for example via Shift+Right-click or the extended context menu hotkey).
    /// </summary>
    public bool ShowExtendedContextMenu { get; init; }
}

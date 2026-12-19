using System.Windows;

namespace Flow.Launcher.PluginSDK;

/// <summary>
/// Context provided when invoking a <see cref="Result"/>'s action or hotkey.
/// </summary>
public record ActionContext
{
    /// <summary>
    /// The screen coordinates of the result's center.
    /// <para/>
    /// Useful to show a popup, like a context menu.
    /// </summary>
    public required Point ResultPosition { get; init; }
}

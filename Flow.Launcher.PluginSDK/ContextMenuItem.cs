using System.Windows.Media;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.PluginSDK;

/// <summary>
/// Describes an item in a <see cref="Result"/>'s context menu.
/// </summary>
public sealed class ContextMenuItem
{
    /// <summary>
    /// A shared separator sentinel for dividing logical groups of menu items.
    /// </summary>
    public static ContextMenuItem Separator { get; } = new() { Header = string.Empty, IsSeparator = true };

    /// <summary>
    /// The display text of the menu item.
    /// </summary>
    public required string Header { get; init; }

    /// <summary>
    /// <see langword="true"/> when this entry represents a visual separator rather than an actionable item.
    /// </summary>
    public bool IsSeparator { get; private init; }

    /// <summary>
    /// Optional Segoe Fluent glyph (e.g. "\uE74D") rendered as the menu item's icon.
    /// </summary>
    public string? Glyph { get; init; }

    /// <summary>
    /// Optional pre-rendered frozen <see cref="ImageSource"/> rendered as the menu item's icon.
    /// Takes precedence over <see cref="Glyph"/>.
    /// </summary>
    public ImageSource? Icon { get; init; }

    /// <summary>
    /// Optional tooltip displayed when hovering over this menu item.
    /// </summary>
    public string? ToolTip { get; init; }

    /// <summary>
    /// Optional hotkey associated with this action, displayed as the menu item's input gesture text.
    /// </summary>
    public HotkeyInfo? Hotkey { get; init; }

    /// <summary>
    /// Optional explicit input gesture text displayed on the menu item (e.g. "Ctrl+C").
    /// When set, takes precedence over <see cref="Hotkey"/>.
    /// </summary>
    public string? InputGestureText { get; init; }

    /// <summary>
    /// Whether the menu item can be invoked. Defaults to <see langword="true"/>.
    /// </summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>
    /// Optional nested submenu items.
    /// </summary>
    public IReadOnlyList<ContextMenuItem>? SubItems { get; init; }

    /// <summary>
    /// Synchronous action executed when this menu item is selected.
    /// Returning <see langword="true"/> hides Flow Launcher's main window.
    /// </summary>
    public Func<ActionContext, bool>? Action { get; init; }

    /// <summary>
    /// Asynchronous action executed when this menu item is selected.
    /// Returning <see langword="true"/> hides Flow Launcher's main window.
    /// </summary>
    public Func<ActionContext, ValueTask<bool>>? AsyncAction { get; init; }

    /// <summary>
    /// Executes this menu item's action.
    /// </summary>
    public ValueTask<bool> ExecuteAsync(ActionContext context) =>
        AsyncAction?.Invoke(context) ?? ValueTask.FromResult(Action?.Invoke(context) ?? false);
}

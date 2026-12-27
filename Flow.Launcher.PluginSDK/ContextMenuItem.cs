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
    /// Whether this menu item's header is rendered bold.
    /// </summary>
    public bool IsBold { get; init; }

    /// <summary>
    /// Whether this menu item can be checked/unchecked by the user.
    /// </summary>
    public bool IsCheckable { get; init; }

    /// <summary>
    /// Whether this menu item is displayed in a checked state.
    /// </summary>
    public bool IsChecked { get; init; }

    /// <summary>
    /// When <see langword="true"/>, activating this item keeps the context menu open.
    /// </summary>
    public bool StaysOpenOnClick { get; init; }

    /// <summary>
    /// When <see langword="true"/>, this item is only shown when the extended context menu is opened.
    /// </summary>
    public bool IsExtendedOnly { get; init; }

    /// <summary>
    /// Optional nested submenu items populated eagerly.
    /// </summary>
    public IReadOnlyList<ContextMenuItem>? SubItems { get; init; }

    /// <summary>
    /// Optional callback that populates nested submenu items lazily when the submenu is first opened.
    /// Takes precedence over <see cref="SubItems"/> when set.
    /// </summary>
    public Func<IReadOnlyList<ContextMenuItem>>? LazySubItems { get; init; }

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

/// <summary>
/// A list of <see cref="ContextMenuItem"/>s paired with an <see cref="IDisposable"/> resource
/// (such as a native shell <c>IContextMenu</c> session) that must stay alive while the menu is open
/// and be disposed once the menu closes.
/// </summary>
public sealed class OwnedContextMenuItems(
    IEnumerable<ContextMenuItem> items,
    IDisposable resource) : List<ContextMenuItem>(items), IDisposable
{
    public void Dispose() => resource.Dispose();
}

/// <summary>
/// Holds the loaded items for an open context menu together with an optional resource
/// disposed after the menu closes.
/// </summary>
public sealed class ContextMenuSession(
    IReadOnlyList<ContextMenuItem> items,
    IDisposable? resource = null) : IDisposable
{
    public static ContextMenuSession Empty { get; } = new([]);

    public IReadOnlyList<ContextMenuItem> Items { get; } = items;

    public void Dispose() => resource?.Dispose();
}

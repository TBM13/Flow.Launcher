using System.Windows;
﻿using System.Windows.Controls;
using System.Windows.Media;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.PluginSDK;

/// <summary>
/// Describes a result of a <see cref="Query"/>.
/// </summary>
public record Result
{
    /// <summary>
    /// The maximum score a result can have.
    /// <para/>
    /// Useful to make a result appear at the top of the list.
    /// </summary>
    public const int MaxScore = int.MaxValue;

    /// <summary>
    /// The title of the result.
    /// </summary>
    public required string Title { get; set; }

    /// <summary>
    /// Provides additional details for the result. This is optional
    /// </summary>
    public string SubTitle { get; set; } = string.Empty;

    /// <summary>
    /// The text that will be copied to the user's clipboard when
    /// Ctrl + C is pressed on this result.
    /// <para/>
    /// If this is the path of a file/directory, flow will copy the actual file/folder.
    /// </summary>
    public string CopyText
    {
        get => string.IsNullOrEmpty(field) ? SubTitle : field;
        set => field = value;
    }

    /// <summary>
    /// Optional custom handler invoked when the user presses Ctrl+C on this result in the main window
    /// (when no text is selected in the query box). When set, takes precedence over <see cref="CopyText"/>.
    /// </summary>
    public Action? CopyAction { get; set; }

    /// <summary>
    /// Optional factory invoked when the user drags this result out of Flow Launcher's results list.
    /// When set, takes precedence over dragging <see cref="CopyText"/> as a file path.
    /// </summary>
    public Func<DataObject?>? CreateDragData { get; set; }

    /// <summary>
    /// When the user presses the autocomplete hotkey on this result (TAB by default),
    /// the query will be replaced with this text.
    /// <para/>
    /// The first value of the tuple indicates whether the current query's action keyword
    /// should be prepended to the text.
    /// </summary>
    public (bool prependActionKeyword, string text)? AutocompleteText { get; set; }

    /// <summary>
    /// The path to an image, or a Segoe Fluent glyph (e.g. "\ue701").
    /// </summary>
    public string? IconOrGlyph { get; set; }

    /// <summary>
    /// Optional pre-rendered <see cref="ImageSource"/> for this result.
    /// When set, takes precedence over <see cref="IconOrGlyph"/>.
    /// </summary>
    /// <remarks>
    /// The assigned <see cref="ImageSource"/> must be frozen (<see cref="System.Windows.Freezable.Freeze"/>)
    /// so it can be safely created on background query threads and does not retain WPF change-tracking handlers.
    /// </remarks>
    public ImageSource? Icon { get; set; }

    /// <summary>
    /// The path to an overlay image, or a Segoe Fluent glyph (e.g. "\uE718"),
    /// rendered on the bottom-left of the result's icon or glyph.
    /// </summary>
    public string? OverlayImageOrGlyph { get; set; }

    /// <summary>
    /// The action that will be executed when the result is selected.
    /// </summary>
    /// <remarks>
    /// If the result of the function is <see langword="true"/>, Flow Launcher's window will be hidden
    /// and the selection will be recorded for result ranking (unless executed from a context menu).
    /// Returning <see langword="false"/> keeps the window open and does not update the selected count
    /// (e.g., for folder/category navigation or failed actions).
    /// </remarks>
    public Func<ActionContext, bool>? Action { get; set; }

    /// <summary>
    /// The async action that will be executed when the result is selected.
    /// </summary>
    /// <remarks>
    /// If the result of the function is <see langword="true"/>, Flow Launcher's window will be hidden
    /// and the selection will be recorded for result ranking (unless executed from a context menu).
    /// Returning <see langword="false"/> keeps the window open and does not update the selected count
    /// (e.g., for folder/category navigation or failed actions).
    /// </remarks>
    public Func<ActionContext, ValueTask<bool>>? AsyncAction { get; set; }

    /// <summary>
    /// Optional per-result handlers for plugin-registered <see cref="ResultHotkeyInfo"/>s, keyed by hotkey ID.
    /// <para/>
    /// When present for a triggered hotkey ID, this handler takes precedence over the hotkey's
    /// shared <see cref="ResultHotkeyInfo.OnHotkeyTriggered"/> handler.
    /// </summary>
    public Dictionary<string, ResultHotkeyHandler>? HotkeyActions { get; set; }

    /// <summary>
    /// Registers a synchronous per-result handler for a plugin-registered <see cref="ResultHotkeyInfo"/>.
    /// </summary>
    public Result AddHotkeyAction(string hotkeyId, Func<ActionContext, bool> action)
    {
        (HotkeyActions ??= new(StringComparer.Ordinal))[hotkeyId] = new ResultHotkeyHandler(action);
        return this;
    }

    /// <summary>
    /// Registers an asynchronous per-result handler for a plugin-registered <see cref="ResultHotkeyInfo"/>.
    /// </summary>
    public Result AddHotkeyAction(string hotkeyId, Func<ActionContext, ValueTask<bool>> asyncAction)
    {
        (HotkeyActions ??= new(StringComparer.Ordinal))[hotkeyId] = new ResultHotkeyHandler(asyncAction);
        return this;
    }

    /// <summary>
    /// Optional hotkey associated with this result (e.g., on context menu items) to render as a shortcut badge.
    /// </summary>
    public HotkeyInfo? Hotkey { get; set; }

    /// <summary>
    /// Priority of the current result.
    /// </summary>
    /// <value>default: 0</value>
    public int Score { get; set; }

    /// <summary>
    /// Whether Flow Launcher should add the user selected count to <see cref="Score"/>.
    /// </summary>
    /// <remarks>
    /// Makes the result more likely to appear at the top of the list depending on how many
    /// times it was previously selected by the user on the current query.
    /// <br/><br/>
    /// Only selections whose <see cref="Action"/> or <see cref="AsyncAction"/> returns
    /// <see langword="true"/> are recorded.
    /// </remarks>
    /// <value>default: true</value>
    public bool AddSelectedCount { get; set; } = true;

    /// <summary>
    /// Additional data associated with this result
    /// </summary>
    /// <example>
    /// As external information for ContextMenu
    /// </example>
    public object? ContextData { get; set; }

    /// <summary>
    /// Tooltip that should be shown when the user hovers over the result.
    /// <para/>
    /// If this is not set, <see cref="Title"/> and <see cref="SubTitle"/> will be shown instead.
    /// </summary>
    public string? ToolTip { get; set; }

    /// <summary>
    /// Customized Preview Panel
    /// </summary>
    /// <remarks>
    /// The preview container's height is constrained to the maximum configured results area height.
    /// Panels that may render taller content should host their scrollable region in a <see cref="ScrollViewer"/>.
    /// </remarks>
    public Lazy<UserControl>? PreviewPanel { get; set; }

    /// <summary>
    /// Contains data used to populate the preview section of this result.
    /// </summary>
    public PreviewInfo Preview { get; set; }

    /// <summary>
    /// The key to identify the record. This is used when FL checks whether the result is the topmost record. Or FL calculates the hashcode of the result for user selected records.
    /// This can be useful when your plugin will change the Title or SubTitle of the result dynamically.
    /// If the plugin does not specific this, FL just uses Title and SubTitle to identify this result.
    /// Note: Because old data does not have this key, we should use null as the default value for consistency.
    /// </summary>
    public string? RecordKey { get; set; } = null;

    /// <summary>
    /// Run this result, asynchronously
    /// </summary>
    /// <param name="context"></param>
    /// <returns></returns>
    public ValueTask<bool> ExecuteAsync(ActionContext context)
    {
        return AsyncAction?.Invoke(context) ?? ValueTask.FromResult(Action?.Invoke(context) ?? false);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return Title + SubTitle + Score;
    }

    /// <summary>
    /// Info of the preview section of a <see cref="Result"/>
    /// </summary>
    public readonly record struct PreviewInfo
    {
        /// <summary>
        /// Full image used for preview panel
        /// </summary>
        public string? PreviewImagePath { get; init; }

        /// <summary>
        /// Result description text that is shown at the bottom of the preview panel.
        /// </summary>
        /// <remarks>
        /// When a value is not set, the <see cref="SubTitle"/> will be used.
        /// </remarks>
        public string? Description { get; init; }
    }
}

namespace PowerLauncher.PluginSDK.Hotkeys;

/// <summary>
/// Well-known hotkey IDs for built-in PowerLauncher application actions.
/// Plugins can pass these IDs to <see cref="API.IHotkeyAPI.GetHotkey"/> to stay consistent
/// with the user's configured navigation and action keys.
/// </summary>
public static class CoreHotkeyIds
{
    public const string OpenResultId = "OpenResult";
    public const string EscapeId = "Escape";
    public const string TogglePreviewId = "TogglePreview";
    public const string AutocompleteId = "Autocomplete";
    public const string SelectNextResultId = "SelectNextResult";
    public const string SelectPreviousResultId = "SelectPreviousResult";
    public const string SelectNextPageId = "SelectNextPage";
    public const string SelectPreviousPageId = "SelectPreviousPage";
    public const string SelectFirstResultId = "SelectFirstResult";
    public const string SelectLastResultId = "SelectLastResult";
    public const string ShowContextMenuId = "ShowContextMenu";
    public const string ShowExtendedContextMenuId = "ShowExtendedContextMenu";
    public const string HideContextMenuId = "HideContextMenu";
    public const string RequeryId = "Requery";
    public const string CopyAlternativeId = "CopyAlternative";
}

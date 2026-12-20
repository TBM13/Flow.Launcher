using CommunityToolkit.Mvvm.ComponentModel;

namespace Flow.Launcher.Plugin.MagicQuery.Settings;

public partial class QueryHotkey : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    public string GetHotkeyId(string pluginId) => $"{pluginId}.QueryHotkey.{Id}";

    public string GetDisplayName() =>
        !string.IsNullOrWhiteSpace(Name)
            ? Name.Trim()
            : !string.IsNullOrWhiteSpace(Query)
                ? $"Query: {Query.Trim()}"
                : "Custom Query";

    public string GetDisplayDescription() =>
        !string.IsNullOrEmpty(Query)
            ? $"Opens Flow Launcher with query: {Query}"
            : "Set a query to open Flow Launcher with.";
}

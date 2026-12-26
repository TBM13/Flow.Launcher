namespace Flow.Launcher.Tests.TestUtilities;

/// <summary>
/// Serializes tests that open live WPF windows and popups so they do not steal OS focus
/// and dismiss each other's ContextMenus or ComboBox dropdowns during parallel test execution.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfUiCollection
{
    public const string Name = "WpfUi";
}

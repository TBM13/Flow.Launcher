namespace PowerLauncher.PluginSDK.Plugins.Interfaces;

/// <summary>
/// Implemented by plugins that can generate a "magic query"
/// when PowerLauncher is opened using the "Magic Query" hotkey.
/// </summary>
public interface IMagicQueryProvider
{
    /// <returns>A query that PowerLauncher will open to, or null to let another plugin generate it.</returns>
    string? GenerateMagicQuery();
}

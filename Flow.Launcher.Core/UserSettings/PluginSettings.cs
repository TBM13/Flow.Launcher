using System.Text.Json.Serialization;
using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Core.UserSettings;

public class PluginsSettings
{
    /// <summary>
    /// Only used for serialization
    /// </summary>
    public Dictionary<string, Plugin> Plugins { get; set; } = [];

    /// <summary>
    /// Plugin IDs in priority order (first = highest priority).
    /// </summary>
    public List<string> PluginOrder { get; set; } = [];

    /// <summary>
    /// Update plugin settings with metadata.
    /// FL will get default values from metadata first and then load settings to metadata
    /// </summary>
    /// <param name="metadatas">Parsed plugin metadatas</param>
    public void UpdatePluginSettings(IEnumerable<PluginMetadata> metadatas)
    {
        foreach (var metadata in metadatas)
        {
            List<string> defaultKeywords = [.. metadata.ActionKeywords];

            if (Plugins.TryGetValue(metadata.ID, out var settings))
            {
                // If settings exist, update settings & metadata value
                // update settings values with metadata
                if (string.IsNullOrEmpty(settings.Version))
                {
                    settings.Version = metadata.Version;
                }
                settings.DefaultActionKeywords = defaultKeywords; // metadata provides default values

                // update metadata values with settings
                if (settings.ActionKeywords?.Count > 0)
                {
                    metadata.ActionKeywords = [.. settings.ActionKeywords];
                }
                else
                {
                    settings.ActionKeywords = [.. defaultKeywords];
                    metadata.ActionKeywords = [.. defaultKeywords];
                }

                metadata.Disabled = settings.Disabled;
            }
            else
            {
                // If settings does not exist, create a new one
                Plugins[metadata.ID] = new Plugin
                {
                    ID = metadata.ID,
                    Name = metadata.Name,
                    Version = metadata.Version,
                    DefaultActionKeywords = defaultKeywords, // metadata provides default values
                    ActionKeywords = [.. defaultKeywords], // use default value
                    Disabled = metadata.Disabled
                };
                metadata.ActionKeywords = [.. defaultKeywords];
            }
        }
    }

    public Plugin? GetPluginSettings(string id) => Plugins.GetValueOrDefault(id);
}

public class Plugin
{
    public required string ID { get; set; }

    public required string Name { get; set; }

    public required string Version { get; set; }

    [JsonIgnore]
    public List<string> DefaultActionKeywords { get; set; } = [];

    public required List<string> ActionKeywords { get; set; }

    /// <summary>
    /// Used only to save the state of the plugin in settings
    /// </summary>
    public bool Disabled { get; set; }
}

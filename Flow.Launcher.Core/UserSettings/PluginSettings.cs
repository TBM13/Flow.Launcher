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
            bool defaultGlobalQueryEnabled = metadata.GlobalQueryEnabled;

            if (Plugins.TryGetValue(metadata.ID, out var settings))
            {
                // If settings exist, update settings & metadata value
                // update settings values with metadata
                if (string.IsNullOrEmpty(settings.Version))
                {
                    settings.Version = metadata.Version;
                }
                settings.DefaultActionKeywords = defaultKeywords; // metadata provides default values
                settings.DefaultGlobalQueryEnabled = defaultGlobalQueryEnabled;

                // update metadata values with settings
                settings.ActionKeywords ??= [];
                if (settings.GlobalQueryEnabled || settings.ActionKeywords.Count > 0)
                {
                    metadata.ActionKeywords = [.. settings.ActionKeywords];
                    metadata.GlobalQueryEnabled = settings.GlobalQueryEnabled;
                }
                else
                {
                    settings.ActionKeywords = [.. defaultKeywords];
                    settings.GlobalQueryEnabled = defaultGlobalQueryEnabled;
                    metadata.ActionKeywords = [.. defaultKeywords];
                    metadata.GlobalQueryEnabled = defaultGlobalQueryEnabled;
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
                    DefaultGlobalQueryEnabled = defaultGlobalQueryEnabled,
                    GlobalQueryEnabled = defaultGlobalQueryEnabled,
                    Disabled = metadata.Disabled
                };
                metadata.ActionKeywords = [.. defaultKeywords];
                metadata.GlobalQueryEnabled = defaultGlobalQueryEnabled;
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

    [JsonIgnore]
    public bool DefaultGlobalQueryEnabled { get; set; }

    public bool GlobalQueryEnabled { get; set; }

    /// <summary>
    /// Used only to save the state of the plugin in settings
    /// </summary>
    public bool Disabled { get; set; }
}

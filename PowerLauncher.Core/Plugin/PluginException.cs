using PowerLauncher.PluginSDK.Plugins;

namespace PowerLauncher.Core.Plugin;

public class PluginException(PluginMetadata metadata, Exception e) : Exception(e.Message, e)
{
    public PluginMetadata Metadata { get; } = metadata;

    public override string ToString()
        => $"""
            {Metadata.Name} Exception:
            Author: {Metadata.Author}
            Version: {Metadata.Version}
            {base.ToString()}
            """;
}

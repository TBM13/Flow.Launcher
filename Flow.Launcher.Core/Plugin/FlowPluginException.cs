using Flow.Launcher.PluginSDK.Plugins;

namespace Flow.Launcher.Core.Plugin;

public class FlowPluginException(PluginMetadata metadata, Exception e) : Exception(e.Message, e)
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

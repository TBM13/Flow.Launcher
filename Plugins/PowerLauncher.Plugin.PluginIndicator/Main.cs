using System.Runtime.CompilerServices;
using PowerLauncher.PluginSDK;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.Plugins;
using PowerLauncher.PluginSDK.Plugins.Interfaces;

namespace PowerLauncher.Plugin.PluginIndicator;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "e45d95b4-5d96-41eb-a606-05a31500c808",
        ActionKeywords = ["?"],
        Name = "Plugin Indicator",
        Description = "List plugin action keywords.",
        Author = "PowerLauncher",
        Version = "1.0.0",
        Icon = new(() => Icons.Plugins),

        Plugin = new Main()
    };
}

public class Main : IPlugin
{
    private PluginInitContext _context = null!;

    public ValueTask InitAsync(PluginInitContext context)
    {
        _context = context;
        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        foreach (PluginMetadata plugin in _context.Plugins.GetAllInitializedPlugins(includeFailed: false))
        {
            if (plugin.Disabled)
                continue;

            foreach (string keyword in plugin.ActionKeywords)
            {
                token.ThrowIfCancellationRequested();

                // Filter results with search term
                bool addSelectedCount = false;
                int score = 0;
                if (!string.IsNullOrWhiteSpace(query.Search))
                {
                    score = _context.StringMatcher.FuzzySearchBest(query.Search, keyword, plugin.Name);
                    if (score <= 0)
                        continue;

                    addSelectedCount = true;
                }

                string autoCompleteText = $"{keyword} ";
                yield return new Result
                {
                    Title = keyword,
                    SubTitle = plugin.Name,
                    Score = score,
                    AddSelectedCount = addSelectedCount,
                    Icon = plugin.Icon?.Value,
                    IconOrGlyph = plugin.Icon is null ? plugin.IcoPath : null,
                    AutocompleteText = (false, autoCompleteText),
                    Action = _ =>
                    {
                        _context.Launcher.ChangeQuery(autoCompleteText);
                        return false;
                    }
                };
            }
        }
    }
}

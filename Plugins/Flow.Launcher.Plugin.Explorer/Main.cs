using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Input;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.Plugin.Explorer.Search;
using Flow.Launcher.Plugin.Explorer.ViewModels;
using Flow.Launcher.Plugin.Explorer.Views;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;

namespace Flow.Launcher.Plugin.Explorer;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "572be03c74c642baae319fc283e561a8",
        ActionKeywords = ["*"],
        Name = "Explorer",
        Description = "Explore and manage files and folders",
        Author = "Jeremy Wu",
        Version = "1.0.0",
        IcoPath = "Images/Plugin.Explorer.png",

        Plugin = new Main()
    };
}

public class Main : ISettingProvider, IPlugin, IContextMenu, IMagicQueryProvider, IHotkeysProvider
{
    internal static PluginInitContext Context { get; private set; } = null!;

    internal static Settings Settings { get; private set; } = null!;

    private SettingsViewModel _viewModel = null!;
    private SearchManager _searchManager = null!;

    public Control CreateSettingPanel()
    {
        return new ExplorerSettings(_viewModel);
    }

    public ValueTask InitAsync(PluginInitContext context)
    {
        Context = context;
        Settings = context.API.LoadSettingJsonStorage<Settings>();

        _viewModel = new SettingsViewModel(context, Settings);
        _searchManager = new SearchManager(Settings, Context);

        return ValueTask.CompletedTask;
    }

    public IEnumerable<HotkeyInfo> RegisterHotkeys()
    {
        string pluginId = PluginMetadataDefinition.Metadata.ID;

        yield return new ResultHotkeyInfo
        {
            Id = $"{pluginId}.OpenContainingFolder",
            Name = "Open containing folder",
            Description = "Opens the folder containing the selected file or folder in File Explorer.",
            DefaultHotkey = new(Key.Return, ModifierKeys.Control),
            CanExecute = static r => r.ContextData is SearchResult { Type: ResultType.File or ResultType.Folder },
            OnHotkeyTriggered = static (r, _) =>
            {
                if (r.ContextData is SearchResult sr)
                {
                    FileExplorerHelper.OpenFolderAndSelectFile(sr.FullPath);
                    return true;
                }

                return false;
            }
        };

        yield return new ResultHotkeyInfo
        {
            Id = $"{pluginId}.RunAsAdministrator",
            Name = "Run as administrator",
            Description = "Opens the selected file with administrator privileges.",
            DefaultHotkey = new(Key.Return, ModifierKeys.Control | ModifierKeys.Shift),
            CanExecute = static r => r.ContextData is SearchResult { Type: ResultType.File },
            OnHotkeyTriggered = static (r, _) =>
            {
                if (r.ContextData is SearchResult sr)
                {
                    ResultManager.OpenFileAsAdmin(sr.FullPath);
                    return true;
                }

                return false;
            }
        };

        yield return new ResultHotkeyInfo
        {
            Id = $"{pluginId}.OpenExtendedContextMenu",
            Name = "Show extended context menu",
            Description = "Opens the extended Windows File Explorer context menu for the selected item.",
            DefaultHotkey = new(Key.Right, ModifierKeys.Shift),
            CanExecute = static r => r.ContextData is SearchResult,
            OnHotkeyTriggered = static (r, c) =>
            {
                if (r.ContextData is SearchResult sr)
                {
                    ResultManager.ShowNativeContextMenu(sr.FullPath, sr.Type, c.ResultPosition, showExtendedmenu: true);
                }

                return false;
            }
        };
    }

    public async IAsyncEnumerable<Result> LoadContextMenusAsync(
        Result selectedResult,
        ActionContext context,
        [EnumeratorCancellation] CancellationToken token = default)
    {
        // Show explorer's native context menu
        if (selectedResult.ContextData is SearchResult record)
        {
            ResultManager.ShowNativeContextMenu(
                record.FullPath, record.Type, context.ResultPosition,
                showExtendedmenu: false);
        }

        yield break;
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        if (query.IsHomeQuery)
            yield break;

        await foreach (Result result in _searchManager.SearchAsync(query, token).ConfigureAwait(false))
            yield return result;
    }

    public string? GenerateMagicQuery()
    {
        string? path = FileExplorerHelper.GetForegroundExplorerPath();
        if (path is null)
            return null;

        if (!Path.EndsInDirectorySeparator(path))
            path += Path.DirectorySeparatorChar;

        return path;
    }
}

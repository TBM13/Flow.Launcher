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
        ID = "155bb045-dd1f-463b-ae2e-e8f1c1f0225f",
        ActionKeywords = [],
        GlobalQueryEnabled = true,
        Name = "Explorer",
        Description = "Explore and manage files and folders",
        Author = "TBM13",
        Version = "1.0.0",
        IcoPath = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),

        Plugin = new Main()
    };
}

public class Main : ISettingProvider, IPlugin, IContextMenu, IMagicQueryProvider, IHotkeysProvider
{
    private SettingsViewModel _viewModel = null!;
    private ResultManager _resultManager = null!;
    private SearchManager _searchManager = null!;

    public Control CreateSettingPanel()
    {
        return new ExplorerSettings(_viewModel);
    }

    public ValueTask InitAsync(PluginInitContext context)
    {
        Settings settings = context.Storage.LoadSettings<Settings>();

        _viewModel = new SettingsViewModel(settings);
        _resultManager = new ResultManager(settings, context);
        _searchManager = new SearchManager(_resultManager, context);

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
            OnHotkeyTriggered = (r, _) =>
            {
                if (r.ContextData is SearchResult sr)
                {
                    _resultManager.OpenFileAsAdmin(sr.FullPath);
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

    public ValueTask DisposeAsync()
    {
        _viewModel?.Detach();
        _viewModel = null!;
        return ValueTask.CompletedTask;
    }
}

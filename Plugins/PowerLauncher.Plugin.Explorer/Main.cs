using System.IO;
using System.Windows.Controls;
using System.Windows.Input;
using PowerLauncher.Interop.Files;
using PowerLauncher.Interop.Shell;
using PowerLauncher.Plugin.Explorer.Search;
using PowerLauncher.Plugin.Explorer.ViewModels;
using PowerLauncher.Plugin.Explorer.Views;
using PowerLauncher.PluginSDK;
using PowerLauncher.PluginSDK.Hotkeys;
using PowerLauncher.PluginSDK.Plugins;
using PowerLauncher.PluginSDK.Plugins.Interfaces;

namespace PowerLauncher.Plugin.Explorer;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "155bb045-dd1f-463b-ae2e-e8f1c1f0225f",
        ActionKeywords = ["exp"],
        GlobalQueryEnabled = true,
        Name = "Explorer",
        Description = "Explore and manage files and folders",
        Author = "PowerLauncher",
        Version = "1.0.0",
        IcoPath = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),

        Plugin = new Main()
    };
}

public class Main : ISettingProvider, IPlugin, IContextMenu, IMagicQueryProvider, IHotkeysProvider
{
    internal static string RunAsAdministratorHotkeyId { get; } = $"{PluginMetadataDefinition.Metadata.ID}.RunAsAdministrator";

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
            Id = RunAsAdministratorHotkeyId,
            Name = "Run as administrator",
            Description = "Opens the selected executable, script, or shortcut with administrator privileges.",
            DefaultHotkey = new(Key.Return, ModifierKeys.Control | ModifierKeys.Shift),
            CanExecute = static r => r.ContextData is SearchResult { Type: ResultType.File, FullPath: var path }
                && FileHelper.CanRunAsAdministrator(Path.GetExtension(path.AsSpan())),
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
    }

    public IEnumerable<ContextMenuItem> LoadContextMenus(Result selectedResult, ActionContext context)
    {
        if (selectedResult.ContextData is SearchResult record)
            return _resultManager.LoadShellContextMenu(record.FullPath, context);

        return [];
    }

    public IAsyncEnumerable<Result> QueryAsync(Query query, CancellationToken token)
        => _searchManager.SearchAsync(query, token);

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

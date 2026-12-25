using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.Plugin.Program.Programs;
using Flow.Launcher.Plugin.Program.Settings;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;

namespace Flow.Launcher.Plugin.Program;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "1acadb24-1a50-46ff-8674-702f4cc40029",
        ActionKeywords = [],
        GlobalQueryEnabled = true,
        Name = "Programs",
        Description = "Search and launch installed programs.",
        Author = "TBM13",
        Version = "1.0.0",
        Icon = new(() =>
        {
            ResourceDictionary dict = (ResourceDictionary)Application.LoadComponent(
                new Uri("/Flow.Launcher.Plugin.Program;component/Resources/Icons.xaml", UriKind.Relative));
            return (ImageSource)dict["ProgramsSearchIcon"];
        }),

        Plugin = new Main()
    };
}

public sealed class Main : IPlugin, ISettingProvider, IContextMenu, IHotkeysProvider
{
    private PluginInitContext _context = null!;
    private Settings.Settings _settings = null!;
    private ProgramIndex _index = null!;
    private SettingsViewModel _viewModel = null!;

    private ResultHotkeyInfo? _openContainingFolderHotkey;
    private ResultHotkeyInfo? _runAsAdminHotkey;

    public async ValueTask InitAsync(PluginInitContext context)
    {
        _context = context;
        _settings = context.Storage.LoadSettings<Settings.Settings>();
        _index = new ProgramIndex(context, _settings);
        _viewModel = new SettingsViewModel(_settings, _index, context);

        await _index.InitializeAsync().ConfigureAwait(false);
    }

    public IEnumerable<HotkeyInfo> RegisterHotkeys()
    {
        string pluginId = PluginMetadataDefinition.Metadata.ID;

        _openContainingFolderHotkey = new ResultHotkeyInfo
        {
            Id = $"{pluginId}.OpenContainingFolder",
            Name = "Open containing folder",
            Description = "Opens the folder containing the selected program in File Explorer.",
            DefaultHotkey = new(Key.Return, ModifierKeys.Control),
            CanExecute = static r => r.ContextData is Win32Program or UwpProgram { Location.Length: > 0 },
            OnHotkeyTriggered = static (r, _) =>
            {
                switch (r.ContextData)
                {
                    case Win32Program win32:
                        FileExplorerHelper.OpenFolderAndSelectFile(win32.FullPath);
                        return true;
                    case UwpProgram uwp when !string.IsNullOrEmpty(uwp.Location):
                        FileExplorerHelper.OpenFolderAndSelectFile(uwp.Location);
                        return true;
                    default:
                        return false;
                }
            }
        };

        _runAsAdminHotkey = new ResultHotkeyInfo
        {
            Id = $"{pluginId}.RunAsAdministrator",
            Name = "Run as administrator",
            Description = "Launches the selected program with administrator privileges.",
            DefaultHotkey = new(Key.Return, ModifierKeys.Control | ModifierKeys.Shift),
            CanExecute = static r => r.ContextData is Win32Program or UwpProgram,
            OnHotkeyTriggered = (r, _) =>
            {
                switch (r.ContextData)
                {
                    case Win32Program win32:
                        win32.Launch(_context, "runas");
                        return true;
                    case UwpProgram uwp:
                        if (!uwp.CanRunElevated)
                        {
                            _context.Notifications.ShowError("Error", "This app is not intended to be run as administrator");
                            return true;
                        }
                        uwp.Launch(_context, elevated: true);
                        return true;
                    default:
                        return false;
                }
            }
        };

        yield return _openContainingFolderHotkey;
        yield return _runAsAdminHotkey;
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        foreach (Result result in _index.Query(query.Search, token))
            yield return result;
    }

    public async IAsyncEnumerable<Result> LoadContextMenusAsync(
        Result selectedResult,
        ActionContext context,
        [EnumeratorCancellation] CancellationToken token = default)
    {
        if (selectedResult.ContextData is not IProgram program)
            yield break;

        foreach (Result menu in program.CreateContextMenus(_context, _openContainingFolderHotkey, _runAsAdminHotkey))
            yield return menu;

        yield return new Result
        {
            Title = "Hide",
            IconOrGlyph = "\xece4",
            Action = _ =>
            {
                _index.HideProgram(program);
                _context.Notifications.Show("Success", "This program will no longer appear in your search results.");
                return false;
            }
        };
    }

    public Control CreateSettingPanel()
    {
        return new SettingsControl(_viewModel);
    }

    public async ValueTask DisposeAsync()
    {
        _viewModel?.Detach();
        _viewModel = null!;

        if (_index is { } index)
        {
            _index = null!;
            await index.DisposeAsync().ConfigureAwait(false);
        }
    }
}

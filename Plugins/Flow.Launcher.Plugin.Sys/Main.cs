using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using Flow.Launcher.Interop;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;

namespace Flow.Launcher.Plugin.Sys;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "CEA08895D2544B019B2E9C5009600DF4",
        ActionKeywords = [">"],
        Name = "System Commands",
        Description = "Provide System related commands. e.g. shutdown,lock, setting etc.",
        Author = "qianlifeng",
        Version = "1.0.0",
        IcoPath = "Images/Plugin.Sys.png",

        Plugin = new Main()
    };
}

public class Main : IPlugin
{
    private PluginInitContext _context = null!;
    private readonly List<Result> _commands = [];

    public ValueTask InitAsync(PluginInitContext context)
    {
        _context = context;
        PopulateCommands();
        return ValueTask.CompletedTask;
    }

    private Result CreateConfirmedPowerCommand(
        string title,
        string subTitle,
        string iconGlyph,
        string confirmPrompt,
        bool saveSettings,
        Action execute) => new()
    {
        Title = title,
        SubTitle = subTitle,
        IconOrGlyph = iconGlyph,
        AddSelectedCount = false,
        Action = _ =>
        {
            MessageBoxResult result = MessageBox.Show(
                confirmPrompt,
                subTitle,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                if (saveSettings)
                    _context.Launcher.SaveAllSettings();

                execute();
            }

            return true;
        }
    };

    private void PopulateCommands()
    {
        const string recycleBinFolder = "shell:RecycleBinFolder";
        _commands.AddRange(
        [
            CreateConfirmedPowerCommand(
                "Shutdown",
                "Shutdown Computer",
                "\xe7e8",
                "Are you sure you want to shutdown the computer?",
                saveSettings: true,
                OSHelper.Shutdown),
            CreateConfirmedPowerCommand(
                "Restart",
                "Restart Computer",
                "\xe777",
                "Are you sure you want to restart the computer?",
                saveSettings: true,
                () => OSHelper.Restart()),
            CreateConfirmedPowerCommand(
                "Restart With Advanced Boot Options",
                "Restart the computer with Advanced Boot Options for Safe and Debugging modes, as well as other options",
                "\xecc5",
                "Are you sure you want to restart the computer with Advanced Boot Options?",
                saveSettings: true,
                () => OSHelper.Restart(advancedBootOptions: true)),
            CreateConfirmedPowerCommand(
                "Log Off/Sign Out",
                "Log off",
                "\xe77b",
                "Are you sure you want to log off?",
                saveSettings: false,
                OSHelper.LogOff),
            new Result
            {
                Title = "Lock",
                SubTitle = "Lock this computer",
                IconOrGlyph = "\xe72e",
                AddSelectedCount = false,
                Action = _ =>
                {
                    OSHelper.Lock();
                    return true;
                }
            },
            new Result
            {
                Title = "Sleep",
                SubTitle = "Put computer to sleep",
                IconOrGlyph = "\xec46",
                AddSelectedCount = false,
                Action = _ =>
                {
                    OSHelper.Suspend();
                    return true;
                }
            },
            new Result
            {
                Title = "Hibernate",
                SubTitle = "Hibernate computer",
                IconOrGlyph = "\xe8be",
                AddSelectedCount = false,
                Action = _ =>
                {
                    OSHelper.Suspend(hibernate: true);
                    return true;
                }
            },
            new Result
            {
                Title = "Open Recycle Bin",
                IconOrGlyph = "\xe74d",
                CopyText = recycleBinFolder,
                AddSelectedCount = false,
                Action = _ =>
                {
                    // No need to de-elevate since we are file explorer which cannot bring security risks
                    Process.Start("explorer", recycleBinFolder)?.Dispose();
                    return true;
                }
            },
            new Result
            {
                Title = "Exit",
                SubTitle = "Exit Flow Launcher",
                IconOrGlyph = "\xe89f",
                AddSelectedCount = false,
                Action = _ =>
                {
                    _context.Launcher.HideMainWindow();
                    Application.Current.Dispatcher.Invoke(() => Application.Current.MainWindow.Close());
                    return true;
                }
            },
            new Result
            {
                Title = "Settings",
                SubTitle = "Open Flow Launcher Settings",
                IconOrGlyph = "\xf210",
                AddSelectedCount = false,
                Action = _ =>
                {
                    _context.Launcher.OpenSettings();
                    return true;
                }
            },
            new Result
            {
                Title = "Garbage Collection",
                IconOrGlyph = "\xE74D",
                AddSelectedCount = false,
                Action = _ =>
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    return true;
                }
            }
        ]);

        _commands.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase));
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        // We do not participate on the home query
        if (query.IsHomeQuery)
            yield break;

        // If there is no search term, return all commands
        if (string.IsNullOrWhiteSpace(query.Search))
        {
            foreach (Result c in _commands)
            {
                token.ThrowIfCancellationRequested();
                yield return c;
            }
            yield break;
        }

        // There is a search term, filter the results
        foreach (Result c in _commands)
        {
            token.ThrowIfCancellationRequested();

            MatchResult match = _context.StringMatcher.FuzzySearchBest(query.Search, c.Title, c.SubTitle);
            if (match.IsThresholdMet)
                yield return c with { Score = match.Score, AddSelectedCount = true };
        }
    }
}

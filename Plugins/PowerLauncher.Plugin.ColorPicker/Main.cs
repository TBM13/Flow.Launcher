using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PowerLauncher.Plugin.ColorPicker.Core;
using PowerLauncher.Plugin.ColorPicker.Preview;
using PowerLauncher.Plugin.ColorPicker.UI;
using PowerLauncher.Plugin.ColorPicker.ViewModels;
using PowerLauncher.Plugin.ColorPicker.Views;
using PowerLauncher.PluginSDK;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.Hotkeys;
using PowerLauncher.PluginSDK.Plugins;
using PowerLauncher.PluginSDK.Plugins.Interfaces;

namespace PowerLauncher.Plugin.ColorPicker;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "c4b9e7a28d314f65a1e09c3b2f8d4e17",
        ActionKeywords = ["color"],
        GlobalQueryEnabled = true,
        Name = "Color Picker",
        Description = "Pick colors from anywhere on screen, preview colors, and convert between color formats.",
        Author = "PowerLauncher",
        Version = "1.0.0",
        Icon = new(() =>
        {
            ResourceDictionary dict = (ResourceDictionary)Application.LoadComponent(
                new Uri("/PowerLauncher.Plugin.ColorPicker;component/Resources/Icons.xaml", UriKind.Relative));
            return (ImageSource)dict["ColorPickerIcon"];
        }),

        Plugin = new Main()
    };
}

public class Main : IPlugin, IHotkeysProvider, ISettingProvider
{
    public const string ActivateHotkeyId = "c4b9e7a28d314f65a1e09c3b2f8d4e17_ActivateColorPicker";

    private static readonly ColorModel DefaultEditorColor = new(9, 62, 252);

    private PluginInitContext? _context;
    private Settings _settings = new();
    private SettingsViewModel? _settingsViewModel;
    private ColorPickerSession? _activeSession;
    private ColorEditorWindow? _editorWindow;
    private bool _reopenEditorOnCancel;

    public ValueTask InitAsync(PluginInitContext context)
    {
        _context = context;
        _settings = context.Storage.LoadSettings<Settings>();
        _settingsViewModel = new SettingsViewModel(
            _settings,
            SaveSettings,
            () => _editorWindow?.ViewModel.RefreshSettingsDrivenViews());
        return ValueTask.CompletedTask;
    }

    public IEnumerable<HotkeyInfo> RegisterHotkeys()
    {
        yield return new GlobalHotkeyInfo
        {
            Id = ActivateHotkeyId,
            Name = "Activate Color Picker",
            Description = "Pick a color from anywhere on screen (Left-click: copy & edit, Middle-click: copy, Right-click: cancel, Scroll: zoom).",
            DefaultHotkey = new(Key.C, ModifierKeys.Windows | ModifierKeys.Shift),
            OnHotkeyTriggered = ToggleOrStartPicker
        };
    }

    public Control CreateSettingPanel()
    {
        _settingsViewModel ??= new SettingsViewModel(
            _settings,
            SaveSettings,
            () => _editorWindow?.ViewModel.RefreshSettingsDrivenViews());
        return new ColorPickerSettings(_settingsViewModel);
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        string search = query.Search.Trim();

        // On global queries, only match strict color literals (e.g. #093efc, rgb(1, 7, 85), hsl(...))
        if (query.ActionKeyword.Length == 0)
        {
            if (search.Length > 0 && ColorParser.TryParseStrict(search, out ColorModel strictColor))
                yield return CreateColorResult(strictColor, score: 300, actionKeyword: string.Empty, addSelectedCount: true);

            yield break;
        }

        // Empty action keyword search (e.g. "color") shows picker and editor actions on top, followed by all named colors
        if (search.Length == 0)
        {
            yield return CreateStartPickerResult(score: 300, addSelectedCount: false);
            yield return CreateOpenEditorResult(score: 280, addSelectedCount: false);

            HashSet<ColorModel> seen = [];
            foreach (NamedColor named in ColorNameHelper.Palette)
            {
                token.ThrowIfCancellationRequested();

                if (!seen.Add(named.Color))
                    continue;

                yield return CreateColorResult(named.Color, score: 0, query.ActionKeyword, addSelectedCount: false, overrideName: named.DisplayName);
            }

            yield break;
        }

        HashSet<ColorModel> yielded = [];
        if (ColorParser.TryParseRelaxed(search, out ColorModel parsed))
        {
            yielded.Add(parsed);
            yield return CreateColorResult(parsed, score: 320, query.ActionKeyword, addSelectedCount: true);
        }

        if (search.Length < 2 || _context?.StringMatcher is not { } matcher)
            yield break;

        int matchCount = 0;
        foreach (NamedColor named in FindMatchingNamedColors(search, matcher, token))
        {
            token.ThrowIfCancellationRequested();

            if (!yielded.Add(named.Color))
                continue;

            yield return CreateColorResult(named.Color, score: 260 - matchCount, query.ActionKeyword, addSelectedCount: true, overrideName: named.DisplayName);
            if (++matchCount >= 12)
                break;
        }
    }

    private Result CreateColorResult(
        ColorModel color,
        int score,
        string actionKeyword,
        bool addSelectedCount,
        string? overrideName = null)
    {
        ColorFormatOptions options = _settings.GetFormatOptions();
        string primaryValue = ColorFormatter.Format(color, _settings.DefaultCopyFormat, options);
        string colorName = overrideName ?? ColorNameHelper.GetNearestColorName(color);

        string subtitle = BuildResultSubtitle(color, colorName, options);

        return new Result
        {
            Title = primaryValue,
            AutocompleteText = (true, primaryValue),
            SubTitle = subtitle,
            CopyText = primaryValue,
            Icon = ColorSwatchHelper.CreateSwatchIcon(color),
            Score = score,
            AddSelectedCount = addSelectedCount,
            Action = _ =>
            {
                OpenEditorWithColor(color);
                return true;
            },
            PreviewPanel = new Lazy<UserControl>(() => new ColorPreviewPanel(
                color,
                _settings,
                text => _context?.Clipboard.Copy(text, showDefaultNotification: true),
                nextQuery => _context?.Launcher.ChangeQuery(
                    string.IsNullOrEmpty(actionKeyword) ? nextQuery : $"{actionKeyword} {nextQuery}")))
        };
    }

    private string BuildResultSubtitle(ColorModel color, string colorName, ColorFormatOptions options)
    {
        string hex = ColorFormatter.Format(color, ColorFormatType.Hex, options);
        string rgb = ColorFormatter.Format(color, ColorFormatType.Rgb, options);
        string hsl = ColorFormatter.Format(color, ColorFormatType.Hsl, options);

        return _settings.DefaultCopyFormat switch
        {
            ColorFormatType.Hex => $"{colorName}  •  {rgb}  •  {hsl}",
            ColorFormatType.Rgb => $"{colorName}  •  {hex}  •  {hsl}",
            ColorFormatType.Hsl => $"{colorName}  •  {hex}  •  {rgb}",
            _ => $"{colorName}  •  {hex}  •  {rgb}"
        };
    }

    private Result CreateStartPickerResult(int score, bool addSelectedCount)
    {
        return new Result
        {
            Title = "Pick Color from Screen",
            SubTitle = "Left-click: copy & open editor  •  Middle-click: copy  •  Scroll: zoom  •  Right-click: cancel",
            Icon = PluginMetadataDefinition.Metadata.Icon!.Value,
            Score = score,
            AddSelectedCount = addSelectedCount,
            Action = _ =>
            {
                // Defer slightly so PowerLauncher finishes hiding before capturing the screen
                RunOnUiThread(() =>
                {
                    _context?.Launcher.HideLauncherWindow();
                    Application.Current?.Dispatcher.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Background,
                        () => StartPicker(fromEditor: false));
                });
                return true;
            }
        };
    }

    private Result CreateOpenEditorResult(int score, bool addSelectedCount)
    {
        ColorModel initial = _settings.GetHistoryColors().FirstOrDefault(DefaultEditorColor);
        return new Result
        {
            Title = "Open Color Picker Editor",
            Icon = PluginMetadataDefinition.Metadata.Icon!.Value,
            Score = score,
            AddSelectedCount = addSelectedCount,
            Action = _ =>
            {
                OpenEditorWithColor(initial, addToHistory: false);
                return true;
            }
        };
    }

    private static IEnumerable<NamedColor> FindMatchingNamedColors(string query, IStringMatcher matcher, CancellationToken token)
    {
        List<(NamedColor Color, int Score)> matches = [];
        foreach (NamedColor entry in ColorNameHelper.Palette)
        {
            token.ThrowIfCancellationRequested();

            int score = matcher.FuzzySearchBest(query, entry.DisplayName, entry.CssName);
            if (score > 0)
                matches.Add((entry, score));
        }

        matches.Sort(static (a, b) =>
        {
            int cmp = b.Score.CompareTo(a.Score);
            return cmp != 0 ? cmp : string.Compare(a.Color.DisplayName, b.Color.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        foreach (var (color, _) in matches)
            yield return color;
    }

    private void ToggleOrStartPicker()
    {
        RunOnUiThread(() =>
        {
            if (_activeSession is { IsActive: true })
            {
                _activeSession.Cancel();
                return;
            }

            StartPicker(fromEditor: false);
        });
    }

    private void StartPicker(bool fromEditor)
    {
        if (_activeSession is { IsActive: true } || _context is null)
            return;

        _reopenEditorOnCancel = fromEditor;
        if (_editorWindow is { IsVisible: true })
            _editorWindow.Hide();

        _activeSession = new ColorPickerSession(_settings, _context.InputCapture, OnPickCompleted, _context.Logger);
        _activeSession.Start();
    }

    private void OnPickCompleted(ColorPickResult result)
    {
        ColorPickerSession? session = _activeSession;
        _activeSession = null;
        session?.Dispose();

        bool shouldReopenOnCancel = _reopenEditorOnCancel;
        _reopenEditorOnCancel = false;

        switch (result.Outcome)
        {
            case ColorPickOutcome.CopyAndOpenEditor:
                {
                    string formatted = ColorFormatter.Format(
                        result.Color,
                        _settings.DefaultCopyFormat,
                        _settings.GetFormatOptions());
                    _context?.Clipboard.Copy(formatted, showDefaultNotification: false);
                    OpenEditorWithColor(result.Color, addToHistory: true);
                    break;
                }

            case ColorPickOutcome.CopyOnly:
                {
                    _settings.AddToHistory(result.Color);
                    SaveSettings();
                    string formatted = ColorFormatter.Format(
                        result.Color,
                        _settings.DefaultCopyFormat,
                        _settings.GetFormatOptions());
                    _context?.Clipboard.Copy(formatted, showDefaultNotification: true);
                    break;
                }

            case ColorPickOutcome.Cancelled:
                {
                    if (shouldReopenOnCancel && _editorWindow is not null)
                    {
                        _editorWindow.Show();
                        _editorWindow.Activate();
                    }

                    break;
                }
        }
    }

    private void OpenEditorWithColor(ColorModel color, bool addToHistory = true)
    {
        RunOnUiThread(() =>
        {
            bool isNewWindow = _editorWindow is null;
            if (_editorWindow is null)
            {
                ColorEditorViewModel viewModel = new(
                    _settings,
                    text => _context?.Clipboard.Copy(text, showDefaultNotification: false),
                    SaveSettings);

                _editorWindow = new ColorEditorWindow(viewModel, () => StartPicker(fromEditor: true));
                _editorWindow.Closed += (_, _) => _editorWindow = null;
            }

            _editorWindow.ViewModel.SelectColor(color, addToHistory);

            if (isNewWindow || !_editorWindow.IsVisible)
            {
                _editorWindow.Show();
                _editorWindow.PositionOnActiveMonitor();
            }

            if (_editorWindow.WindowState == WindowState.Minimized)
                _editorWindow.WindowState = WindowState.Normal;

            _editorWindow.Topmost = true;
            _editorWindow.Activate();
        });
    }

    private void SaveSettings()
    {
        _context?.Storage.SaveSettings<Settings>();
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.InvokeAsync(action);
    }

    public async ValueTask DisposeAsync()
    {
        _settingsViewModel?.Detach();
        _settingsViewModel = null;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            DisposeUiResources();
        }
        else if (!dispatcher.HasShutdownStarted)
        {
            await dispatcher.InvokeAsync(DisposeUiResources).Task.ConfigureAwait(false);
        }
    }

    private void DisposeUiResources()
    {
        _activeSession?.Dispose();
        _activeSession = null;

        _editorWindow?.Close();
        _editorWindow = null;
    }
}

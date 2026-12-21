using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Flow.Launcher.Plugin.ColorPicker.Core;
using Flow.Launcher.Plugin.ColorPicker.Preview;
using Flow.Launcher.Plugin.ColorPicker.UI;
using Flow.Launcher.Plugin.ColorPicker.ViewModels;
using Flow.Launcher.Plugin.ColorPicker.Views;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;

namespace Flow.Launcher.Plugin.ColorPicker;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "c4b9e7a28d314f65a1e09c3b2f8d4e17",
        ActionKeywords = ["*"],
        Name = "Color Picker",
        Description = "Pick colors from anywhere on screen, preview colors, and convert between color formats.",
        Author = "TBM13",
        Version = "1.0.0",
        Icon = new(() =>
        {
            ResourceDictionary dict = (ResourceDictionary)Application.LoadComponent(
                new Uri("/Flow.Launcher.Plugin.ColorPicker;component/Resources/Icons.xaml", UriKind.Relative));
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
        if (query.IsHomeQuery || string.IsNullOrWhiteSpace(query.Search))
            yield break;

        string search = query.Search.Trim();

        // 1. Direct color literal anywhere in global search (e.g. #093efc, rgb(1, 7, 85), hsl(236, 98%, 17%))
        if (ColorParser.TryParseStrict(search, out ColorModel strictColor))
        {
            yield return CreateColorResult(strictColor, score: 300);
            yield break;
        }

        // 2. Explicit "color ..." prefix for named colors, bare hex, and picker actions
        if (search.Equals("color", StringComparison.OrdinalIgnoreCase)
            || search.Equals("color picker", StringComparison.OrdinalIgnoreCase)
            || search.Equals("colorpicker", StringComparison.OrdinalIgnoreCase)
            || search.Equals("pick color", StringComparison.OrdinalIgnoreCase)
            || search.Equals("eyedropper", StringComparison.OrdinalIgnoreCase))
        {
            yield return CreateStartPickerResult(score: 300);
            yield return CreateOpenEditorResult(score: 280);
            yield break;
        }

        if (search.StartsWith("color ", StringComparison.OrdinalIgnoreCase))
        {
            string arg = search[6..].Trim();

            HashSet<ColorModel> yielded = [];
            if (ColorParser.TryParseRelaxed(arg, out ColorModel parsed))
            {
                yielded.Add(parsed);
                yield return CreateColorResult(parsed, score: 320);
            }

            if (arg.Length >= 2)
            {
                int matchCount = 0;
                foreach (NamedColor named in FindMatchingNamedColors(arg))
                {
                    if (token.IsCancellationRequested)
                        yield break;

                    if (!yielded.Add(named.Color))
                        continue;

                    yield return CreateColorResult(named.Color, score: 260 - matchCount, overrideName: named.DisplayName);
                    if (++matchCount >= 12)
                        break;
                }
            }
        }
    }

    private Result CreateColorResult(ColorModel color, int score, string? overrideName = null)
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
            AddSelectedCount = false,
            Action = _ =>
            {
                OpenEditorWithColor(color);
                return true;
            },
            PreviewPanel = new Lazy<UserControl>(() => new ColorPreviewPanel(
                color,
                _settings,
                text => _context?.Clipboard.Copy(text, showDefaultNotification: true),
                nextQuery => _context?.Launcher.ChangeQuery(nextQuery)))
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

    private Result CreateStartPickerResult(int score)
    {
        return new Result
        {
            Title = "Pick Color from Screen",
            SubTitle = "Left-click: copy & open editor  •  Middle-click: copy  •  Scroll: zoom  •  Right-click: cancel",
            Icon = PluginMetadataDefinition.Metadata.Icon!.Value,
            Score = score,
            Action = _ =>
            {
                // Defer slightly so Flow Launcher finishes hiding before capturing the screen
                RunOnUiThread(() =>
                {
                    _context?.Launcher.HideMainWindow();
                    Application.Current?.Dispatcher.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Background,
                        () => StartPicker(fromEditor: false));
                });
                return true;
            }
        };
    }

    private Result CreateOpenEditorResult(int score)
    {
        ColorModel initial = _settings.GetHistoryColors().FirstOrDefault(DefaultEditorColor);
        return new Result
        {
            Title = "Open Color Picker Editor",
            SubTitle = "Customize colors, view shades, and copy across formats",
            Icon = PluginMetadataDefinition.Metadata.Icon!.Value,
            Score = score,
            Action = _ =>
            {
                OpenEditorWithColor(initial, addToHistory: false);
                return true;
            }
        };
    }

    private IEnumerable<NamedColor> FindMatchingNamedColors(string query)
    {
        List<(NamedColor Color, int Rank)> matches = [];
        foreach (NamedColor entry in ColorNameHelper.Palette)
        {
            if (entry.DisplayName.StartsWith(query, StringComparison.OrdinalIgnoreCase)
                || entry.CssName.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add((entry, 0));
            }
            else if (entry.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || entry.CssName.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add((entry, 1));
            }
        }

        matches.Sort((a, b) =>
        {
            int cmp = a.Rank.CompareTo(b.Rank);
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
        if (_activeSession is { IsActive: true })
            return;

        _reopenEditorOnCancel = fromEditor;
        if (_editorWindow is { IsVisible: true })
            _editorWindow.Hide();

        _activeSession = new ColorPickerSession(_settings, OnPickCompleted);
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

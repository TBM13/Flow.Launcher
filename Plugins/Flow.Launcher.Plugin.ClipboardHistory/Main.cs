using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Flow.Launcher.Interop;
using Flow.Launcher.Plugin.ClipboardHistory.Core;
using Flow.Launcher.Plugin.ClipboardHistory.Preview;
using Flow.Launcher.Plugin.ClipboardHistory.UI;
using Flow.Launcher.Plugin.ClipboardHistory.ViewModels;
using Flow.Launcher.Plugin.ClipboardHistory.Views;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;

namespace Flow.Launcher.Plugin.ClipboardHistory;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "8f4d2c19e6b34a78b5c09e1f3a7d6b42",
        ActionKeywords = ["cb"],
        GlobalQueryEnabled = false,
        Name = "Clipboard History",
        Description = "View, search, pin, and paste recent clipboard items including text, images, and files.",
        Author = "TBM13",
        Version = "1.0.0",
        Icon = new(() =>
        {
            ResourceDictionary dict = (ResourceDictionary)Application.LoadComponent(
                new Uri("/Flow.Launcher.Plugin.ClipboardHistory;component/Resources/Icons.xaml", UriKind.Relative));
            return (ImageSource)dict["ClipboardHistoryIcon"];
        }),
        Plugin = new Main()
    };
}

public sealed class Main : IPlugin, IContextMenu, IHotkeysProvider, ISettingProvider
{
    public const string OpenPopupHotkeyId = "8f4d2c19e6b34a78b5c09e1f3a7d6b42_OpenPopup";
    public const string PinEntryHotkeyId = "8f4d2c19e6b34a78b5c09e1f3a7d6b42_PinEntry";
    public const string DeleteEntryHotkeyId = "8f4d2c19e6b34a78b5c09e1f3a7d6b42_DeleteEntry";

    private readonly bool _enableClipboardMonitor;
    private readonly ClipboardHistoryStore _store;
    private readonly ClipboardDragDropHelper _dragDropHelper = new();

    private PluginInitContext? _context;
    private Settings _settings = new();
    private SettingsViewModel? _settingsViewModel;
    private IClipboardPlatformService? _platformService;
    private ClipboardMonitor? _clipboardMonitor;
    private ClipboardPopupWindow? _popupWindow;

    private ResultHotkeyInfo? _pinHotkeyInfo;
    private ResultHotkeyInfo? _deleteHotkeyInfo;
    private CancellationTokenSource? _captureCts;
    private bool _historySubscribed;
    private bool _disposed;

    public Main()
        : this(platformService: null, enableClipboardMonitor: true, store: null)
    {
    }

    internal Main(
        IClipboardPlatformService? platformService,
        bool enableClipboardMonitor = false,
        ClipboardHistoryStore? store = null)
    {
        _platformService = platformService;
        _enableClipboardMonitor = enableClipboardMonitor;
        _store = store ?? new ClipboardHistoryStore();
    }

    internal ClipboardHistoryStore Store => _store;

    public async ValueTask InitAsync(PluginInitContext context)
    {
        _disposed = false;
        _context = context;
        _settings = context.Storage.LoadSettings<Settings>();
        _store.SetMaxItems(_settings.MaxHistoryCount);
        _dragDropHelper.CleanupTempFiles();

        _platformService ??= new WpfClipboardPlatformService(context.Logger);
        _settingsViewModel?.Detach();
        _settingsViewModel = new SettingsViewModel(_settings, _store, SaveSettings);
        SubscribeHistoryChanged();

        if (_enableClipboardMonitor)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is not null && !dispatcher.HasShutdownStarted)
            {
                await dispatcher.InvokeAsync(StartClipboardMonitoring).Task.ConfigureAwait(false);
            }
        }
    }

    public IEnumerable<HotkeyInfo> RegisterHotkeys()
    {
        yield return new GlobalHotkeyInfo
        {
            Id = OpenPopupHotkeyId,
            Name = "Open Clipboard History Popup",
            Description = "Open or toggle the clipboard history popup at the mouse cursor.",
            DefaultHotkey = default,
            OnHotkeyTriggered = TogglePopup
        };

        _pinHotkeyInfo = new ResultHotkeyInfo
        {
            Id = PinEntryHotkeyId,
            Name = "Pin / Unpin Clipboard Entry",
            Description = "Toggle pinned status on the selected clipboard history entry.",
            DefaultHotkey = new(Key.P, ModifierKeys.Control),
            CanExecute = static result => result.ContextData is ClipboardEntry,
            OnHotkeyTriggered = (result, _) =>
            {
                if (result.ContextData is ClipboardEntry entry)
                    _store.TogglePin(entry.Id);

                return false;
            }
        };
        yield return _pinHotkeyInfo;

        _deleteHotkeyInfo = new ResultHotkeyInfo
        {
            Id = DeleteEntryHotkeyId,
            Name = "Delete Clipboard Entry",
            Description = "Delete the selected entry from clipboard history.",
            DefaultHotkey = new(Key.Delete, ModifierKeys.Shift),
            CanExecute = static result => result.ContextData is ClipboardEntry,
            OnHotkeyTriggered = (result, _) =>
            {
                if (result.ContextData is ClipboardEntry entry)
                    _store.Remove(entry.Id);

                return false;
            }
        };
        yield return _deleteHotkeyInfo;
    }

    public Control CreateSettingPanel()
    {
        _settingsViewModel ??= new SettingsViewModel(_settings, _store, SaveSettings);
        return new ClipboardHistorySettings(_settingsViewModel);
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        string search = query.Search.Trim();
        IReadOnlyList<(ClipboardEntry Entry, int Score)> matches = _store.Search(search, _context?.StringMatcher);

        if (matches.Count == 0)
        {
            if (_store.Count == 0)
            {
                yield return new Result
                {
                    Title = "Clipboard history is empty",
                    SubTitle = "Copy text, images, or files and they will appear here",
                    IconOrGlyph = "\uE8C8",
                    Score = 0,
                    AddSelectedCount = false,
                    Action = _ => false
                };
            }
            else
            {
                yield return new Result
                {
                    Title = "No matching clipboard entries",
                    SubTitle = $"No entries matched \"{search}\"",
                    IconOrGlyph = "\uE721",
                    Score = 0,
                    AddSelectedCount = false,
                    Action = _ => false
                };
            }

            yield break;
        }

        DateTimeOffset now = DateTimeOffset.Now;
        foreach ((ClipboardEntry entry, int score) in matches)
        {
            token.ThrowIfCancellationRequested();
            yield return CreateEntryResult(entry, score, now);
        }
    }

    public async IAsyncEnumerable<Result> LoadContextMenusAsync(
        Result selectedResult,
        ActionContext context,
        [EnumeratorCancellation] CancellationToken token)
    {
        if (selectedResult.ContextData is not ClipboardEntry entry)
            yield break;

        token.ThrowIfCancellationRequested();

        if (!_settings.AutoPaste)
        {
            yield return new Result
            {
                Title = "Paste into previous window",
                SubTitle = "Copy to clipboard and paste immediately (Ctrl+V)",
                IconOrGlyph = "\uE77F",
                Score = 400,
                AddSelectedCount = false,
                AsyncAction = async _ =>
                {
                    await CopyEntryAsync(entry, autoPaste: true, targetForegroundHwnd: 0, waitForMainWindowHide: true)
                        .ConfigureAwait(false);
                    return true;
                }
            };
        }

        yield return new Result
        {
            Title = entry.IsPinned ? "Unpin entry" : "Pin",
            SubTitle = entry.IsPinned
                ? "Allow this entry to move normally in clipboard history"
                : "Keep this entry at the top and protect it from eviction",
            IconOrGlyph = entry.IsPinned ? "\uE77A" : "\uE718",
            Hotkey = _pinHotkeyInfo,
            Score = 300,
            AddSelectedCount = false,
            Action = _ =>
            {
                _store.TogglePin(entry.Id);
                return false;
            }
        };

        yield return new Result
        {
            Title = "Delete from history",
            SubTitle = "Remove this item from clipboard history",
            IconOrGlyph = "\uE74D",
            Hotkey = _deleteHotkeyInfo,
            Score = 200,
            AddSelectedCount = false,
            Action = _ =>
            {
                _store.Remove(entry.Id);
                return false;
            }
        };

        int unpinnedCount = _store.Count - _store.PinnedCount;
        if (unpinnedCount > 0)
        {
            yield return new Result
            {
                Title = "Clear all history",
                SubTitle = $"Remove {unpinnedCount} unpinned {(unpinnedCount == 1 ? "entry" : "entries")}",
                IconOrGlyph = "\uE894",
                Score = 100,
                AddSelectedCount = false,
                Action = _ =>
                {
                    _store.Clear(includePinned: false);
                    return false;
                }
            };
        }
    }

    private DataObject? TryCreateDragData(ClipboardEntry entry)
    {
        try
        {
            return _dragDropHelper.CreateDragData(entry);
        }
        catch (Exception ex)
        {
            _context?.Logger.LogError(ex, $"Failed to create drag data for clipboard entry ({entry.Kind})");
            return null;
        }
    }

    private Result CreateEntryResult(ClipboardEntry entry, int score, DateTimeOffset now)
    {
        string? iconOrGlyph = entry.Kind switch
        {
            ClipboardEntryKind.Text => "\uE8C8",
            ClipboardEntryKind.Files => entry.FilePaths[0],
            ClipboardEntryKind.Image => entry.Thumbnail is null ? "\uEB9F" : null,
            _ => "\uE8C8"
        };

        string copyText = entry.Kind switch
        {
            ClipboardEntryKind.Text => entry.Text ?? string.Empty,
            ClipboardEntryKind.Files => entry.FilePaths[0],
            _ => entry.SingleLinePreview
        };

        return new Result
        {
            Title = entry.SingleLinePreview,
            SubTitle = entry.FormatSubtitle(now),
            Icon = entry.Kind == ClipboardEntryKind.Image ? entry.Thumbnail : null,
            IconOrGlyph = iconOrGlyph,
            OverlayImageOrGlyph = entry.IsPinned ? "\uE718" : null,
            CopyText = copyText,
            CopyAction = () => _ = CopyEntryAsync(entry, autoPaste: false, targetForegroundHwnd: 0, waitForMainWindowHide: false),
            CreateDragData = () => TryCreateDragData(entry),
            Score = score,
            AddSelectedCount = false,
            ContextData = entry,
            RecordKey = entry.Id.ToString("N"),
            PreviewPanel = new Lazy<UserControl>(() => new ClipboardPreviewPanel(entry)),
            AsyncAction = async _ =>
            {
                await CopyEntryAsync(
                    entry,
                    autoPaste: _settings.AutoPaste,
                    targetForegroundHwnd: 0,
                    waitForMainWindowHide: _settings.AutoPaste).ConfigureAwait(false);
                return true;
            }
        };
    }

    internal async Task<bool> CopyEntryAsync(
        ClipboardEntry entry,
        bool autoPaste,
        nint targetForegroundHwnd,
        bool waitForMainWindowHide)
    {
        if (_platformService is null)
            return false;

        bool written = await _platformService.WriteEntryAsync(entry).ConfigureAwait(false);
        if (!written)
        {
            _context?.Notifications.ShowError("Clipboard History", "Failed to write item to clipboard.");
            return false;
        }

        _store.PromoteToTop(entry.Id);

        if (autoPaste)
        {
            _ = _platformService.PasteToWindowAsync(
                targetForegroundHwnd,
                waitForMainWindowHide,
                isMainWindowVisible: () => _context?.Launcher.IsMainWindowVisible == true);
        }
        else
        {
            string label = entry.Kind switch
            {
                ClipboardEntryKind.Image => $"Copied image ({entry.ImageWidth} × {entry.ImageHeight})",
                ClipboardEntryKind.Files => entry.FilePaths.Count == 1
                    ? "Copied file"
                    : $"Copied {entry.FilePaths.Count} files",
                _ => "Copied text"
            };
            _context?.Notifications.Show("Clipboard History", label);
        }

        return true;
    }

    private void TogglePopup()
    {
        RunOnUiThread(() =>
        {
            if (_disposed)
                return;

            if (_popupWindow is { IsVisible: true })
            {
                _popupWindow.HidePopup();
                return;
            }

            nint previousForeground = _platformService?.GetForegroundWindow() ?? 0;

            if (_popupWindow is null)
            {
                ClipboardPopupViewModel vm = new(
                    _store,
                    () => _context?.StringMatcher,
                    onSelectEntry: (entry, copyOnly, prevHwnd) =>
                        _ = CopyEntryAsync(
                            entry,
                            autoPaste: !copyOnly && _settings.AutoPaste,
                            targetForegroundHwnd: prevHwnd,
                            waitForMainWindowHide: false));

                _popupWindow = new ClipboardPopupWindow(
                    vm,
                    () => _context?.Hotkeys,
                    TryCreateDragData);
                _popupWindow.Closed += (_, _) => _popupWindow = null;
            }

            _popupWindow.ShowAtCursor(previousForeground);
        });
    }

    private void StartClipboardMonitoring()
    {
        if (_disposed || _clipboardMonitor is not null)
            return;

        try
        {
            _clipboardMonitor = new ClipboardMonitor();
            _clipboardMonitor.ClipboardUpdated += OnClipboardUpdated;
            _ = CaptureCurrentClipboardAsync();
        }
        catch (Exception ex)
        {
            _context?.Logger.LogError(ex, $"Failed to initialize Win32 clipboard monitor");
        }
    }

    private void OnClipboardUpdated()
    {
        if (_disposed || _platformService is null)
            return;

        uint currentSeq = _platformService.GetClipboardSequenceNumber();
        if (currentSeq != 0 && currentSeq == _platformService.LastWrittenSequenceNumber)
            return;

        _ = CaptureCurrentClipboardAsync();
    }

    internal async Task CaptureCurrentClipboardAsync()
    {
        if (_disposed || _platformService is null)
            return;

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? previous = Interlocked.Exchange(ref _captureCts, nextCts);
        if (previous is not null)
        {
            try { previous.Cancel(); } catch { }
            previous.Dispose();
        }

        try
        {
            ClipboardEntry? entry = await _platformService.ReadCurrentClipboardAsync(nextCts.Token).ConfigureAwait(false);
            if (entry is not null && !nextCts.IsCancellationRequested && !_disposed)
                _store.AddOrPromote(entry);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _context?.Logger.LogError(ex, $"Failed to capture clipboard contents");
        }
    }

    private void SubscribeHistoryChanged()
    {
        if (!_historySubscribed)
        {
            _store.HistoryChanged += OnStoreHistoryChanged;
            _historySubscribed = true;
        }
    }

    private void UnsubscribeHistoryChanged()
    {
        if (_historySubscribed)
        {
            _store.HistoryChanged -= OnStoreHistoryChanged;
            _historySubscribed = false;
        }
    }

    private void CancelPendingCapture()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _captureCts, null);
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
    }

    private void OnStoreHistoryChanged()
    {
        if (_disposed)
            return;

        IReadOnlyList<ClipboardEntry> snapshot = _store.GetSnapshot();
        HashSet<Guid> activeIds = new(snapshot.Count);
        for (int i = 0; i < snapshot.Count; i++)
            activeIds.Add(snapshot[i].Id);
        _dragDropHelper.PruneRemovedEntries(activeIds);

        if (_context?.Launcher.IsPluginActiveInCurrentQuery(PluginMetadataDefinition.Metadata.ID) == true)
            _context.Launcher.ReQuery(reselect: true);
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
        else if (!dispatcher.HasShutdownStarted)
            dispatcher.InvokeAsync(action);
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        UnsubscribeHistoryChanged();
        CancelPendingCapture();

        _store.Clear(includePinned: true);
        _dragDropHelper.CleanupTempFiles();

        _settingsViewModel?.Detach();
        _settingsViewModel = null;
        _pinHotkeyInfo = null;
        _deleteHotkeyInfo = null;
        _context = null;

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
        if (_clipboardMonitor is not null)
        {
            _clipboardMonitor.ClipboardUpdated -= OnClipboardUpdated;
            _clipboardMonitor.Dispose();
            _clipboardMonitor = null;
        }

        if (_popupWindow is not null)
        {
            _popupWindow.AllowClose = true;
            _popupWindow.Close();
            _popupWindow = null;
        }
    }
}

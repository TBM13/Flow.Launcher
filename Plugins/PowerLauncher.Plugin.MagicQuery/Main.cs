using System.ComponentModel;
using System.IO;
using System.Windows.Controls;
using PowerLauncher.Interop;
using PowerLauncher.Interop.Programs;
using PowerLauncher.Plugin.MagicQuery.Settings;
using PowerLauncher.PluginSDK;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.Hotkeys;
using PowerLauncher.PluginSDK.Plugins;
using PowerLauncher.PluginSDK.Plugins.Interfaces;

namespace PowerLauncher.Plugin.MagicQuery;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "8f4b2c71-3d9e-4a1b-9c6e-2f5a8d1e4b3c",
        ActionKeywords = [],
        Name = "Magic Query",
        Description = "Configure custom magic queries based on the active window and map global hotkeys to specific queries.",
        Author = "PowerLauncher",
        Version = "1.0.0",
        IcoPath = "Images/Plugin.MagicQuery.png",

        Plugin = new Main()
    };
}

public sealed class Main : IPlugin, ISettingProvider, IMagicQueryProvider, IHotkeysProvider
{
    private readonly Dictionary<QueryHotkey, GlobalHotkeyInfo> _registeredHotkeys = [];
    private PluginInitContext _context = null!;
    private Settings.Settings _settings = null!;
    private SettingsViewModel _viewModel = null!;

    internal SettingsViewModel ViewModel => _viewModel;

    public Control CreateSettingPanel() => new SettingsControl(_viewModel);

    public ValueTask InitAsync(PluginInitContext context)
    {
        _context = context;
        _settings = context.Storage.LoadSettings<Settings.Settings>();
        NormalizeQueryHotkeyIds();
        _viewModel = new SettingsViewModel(_settings, OnQueryHotkeyAdded, OnQueryHotkeyRemoved);
        return ValueTask.CompletedTask;
    }

    public IEnumerable<HotkeyInfo> RegisterHotkeys()
    {
        foreach (QueryHotkey entry in _settings.QueryHotkeys)
            yield return CreateAndTrackHotkey(entry);
    }

    private void NormalizeQueryHotkeyIds()
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (QueryHotkey entry in _settings.QueryHotkeys)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || !seen.Add(entry.Id))
            {
                entry.Id = Guid.NewGuid().ToString("N");
                seen.Add(entry.Id);
            }
        }
    }

    private GlobalHotkeyInfo CreateAndTrackHotkey(QueryHotkey entry)
    {
        if (_registeredHotkeys.TryGetValue(entry, out GlobalHotkeyInfo? existing))
            return existing;

        string pluginId = _context?.CurrentPluginMetadata.ID ?? PluginMetadataDefinition.Metadata.ID;
        GlobalHotkeyInfo info = new()
        {
            Id = entry.GetHotkeyId(pluginId),
            Name = entry.GetDisplayName(),
            Description = entry.GetDisplayDescription(),
            DefaultHotkey = default,
            OnHotkeyTriggered = () => TriggerQueryHotkey(entry)
        };

        _registeredHotkeys[entry] = info;
        entry.PropertyChanged += OnQueryHotkeyPropertyChanged;
        return info;
    }

    private void OnQueryHotkeyPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not QueryHotkey entry || !_registeredHotkeys.TryGetValue(entry, out GlobalHotkeyInfo? info))
            return;

        if (e.PropertyName is nameof(QueryHotkey.Name) or nameof(QueryHotkey.Query) or "")
        {
            info.Name = entry.GetDisplayName();
            info.Description = entry.GetDisplayDescription();
        }
    }

    private void OnQueryHotkeyAdded(QueryHotkey entry)
    {
        GlobalHotkeyInfo info = CreateAndTrackHotkey(entry);
        _context.Hotkeys.Register(_context.CurrentPluginMetadata.ID, info);
        _context.Storage.SaveSettings<Settings.Settings>();
    }

    private void OnQueryHotkeyRemoved(QueryHotkey entry)
    {
        entry.PropertyChanged -= OnQueryHotkeyPropertyChanged;

        string hotkeyId = _registeredHotkeys.Remove(entry, out GlobalHotkeyInfo? info)
            ? info.Id
            : entry.GetHotkeyId(_context.CurrentPluginMetadata.ID);

        _context.Hotkeys.Unregister(hotkeyId, removeSavedBinding: true);
        _context.Storage.SaveSettings<Settings.Settings>();
    }

    private void TriggerQueryHotkey(QueryHotkey entry)
    {
        ILauncherAPI launcher = _context.Launcher;
        if (!launcher.IsLauncherWindowVisible)
            launcher.ShowLauncherWindow();

        launcher.ChangeQuery(entry.Query ?? string.Empty);
    }

    public ValueTask DisposeAsync()
    {
        foreach (QueryHotkey entry in _registeredHotkeys.Keys)
            entry.PropertyChanged -= OnQueryHotkeyPropertyChanged;

        _registeredHotkeys.Clear();
        return ValueTask.CompletedTask;
    }

    public string? GenerateMagicQuery()
    {
        if (_settings.Rules.Count == 0)
            return null;

        nint hwnd = WindowHelper.GetForegroundWindow();
        if (hwnd == 0)
            return null;

        uint pid;
        try
        {
            _ = WindowHelper.GetWindowThreadProcessId(hwnd, out pid);
            uint currentPid = (uint)Environment.ProcessId;
            while (pid == currentPid)
            {
                hwnd = WindowHelper.GetNextVisibleWindow(hwnd);
                if (hwnd == 0)
                    return null;

                _ = WindowHelper.GetWindowThreadProcessId(hwnd, out pid);
            }
        }
        catch (Win32Exception)
        {
            return null;
        }

        string? windowTitle = null;
        try
        {
            windowTitle = WindowHelper.GetWindowTitle(hwnd);
        }
        catch (Win32Exception)
        {
        }

        string? processPath = null;
        try
        {
            processPath = ProcessHelper.GetProcessFileName(pid);
        }
        catch (Exception ex) when (ex is Win32Exception or PathTooLongException)
        {
        }

        foreach (MagicQueryRule rule in _settings.Rules)
        {
            string? result = rule.TryMatch(windowTitle, processPath);
            if (result is not null)
                return result;
        }

        return null;
    }
}

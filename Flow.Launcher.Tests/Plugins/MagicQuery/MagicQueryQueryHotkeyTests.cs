using Flow.Launcher.Plugin.MagicQuery;
using Flow.Launcher.Plugin.MagicQuery.Settings;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.PluginSDK.Plugins;
using Microsoft.Extensions.Logging.Abstractions;
using MagicQueryMain = Flow.Launcher.Plugin.MagicQuery.Main;
using MagicQuerySettings = Flow.Launcher.Plugin.MagicQuery.Settings.Settings;

namespace Flow.Launcher.Tests.Plugins.MagicQuery;

public class MagicQueryQueryHotkeyTests
{
    [Fact]
    public void QueryHotkey_DisplayNameAndDescription_UseFallbacks()
    {
        QueryHotkey empty = new();
        Assert.Equal("Custom Query", empty.GetDisplayName());
        Assert.Equal("Set a query to open Flow Launcher with.", empty.GetDisplayDescription());

        QueryHotkey queryOnly = new() { Query = "calc " };
        Assert.Equal("Query: calc", queryOnly.GetDisplayName());
        Assert.Equal("Opens Flow Launcher with query: calc ", queryOnly.GetDisplayDescription());

        QueryHotkey named = new() { Name = "  Calculator  ", Query = "calc " };
        Assert.Equal("Calculator", named.GetDisplayName());
        Assert.Equal("Opens Flow Launcher with query: calc ", named.GetDisplayDescription());
    }

    [Fact]
    public async Task Main_RegisterHotkeys_NormalizesIds_UpdatesMetadataLive_AndTriggersQuery()
    {
        MagicQuerySettings settings = new();
        QueryHotkey entry1 = new() { Id = "", Name = "Calc", Query = "calc " };
        QueryHotkey entry2 = new() { Id = "dup", Name = "", Query = "g " };
        QueryHotkey entry3 = new() { Id = "dup", Name = "Settings", Query = "s " };
        settings.QueryHotkeys.Add(entry1);
        settings.QueryHotkeys.Add(entry2);
        settings.QueryHotkeys.Add(entry3);

        FakePublicAPI api = new(settings);
        MagicQueryMain plugin = new();
        PluginMetadata metadata = new()
        {
            ID = PluginMetadataDefinition.Metadata.ID,
            Name = "Magic Query",
            Author = "Test",
            Version = "1.0.0",
            Description = "Test",
            ActionKeywords = [],
            IcoPath = "test.png",
            Plugin = plugin
        };

        await plugin.InitAsync(new PluginInitContext
        {
            API = api,
            CurrentPluginMetadata = metadata,
            Logger = new Logger<MagicQueryMain>(NullLoggerFactory.Instance)
        });

        // IDs were normalized to be non-empty and unique
        Assert.False(string.IsNullOrWhiteSpace(entry1.Id));
        Assert.NotEqual(entry2.Id, entry3.Id);

        List<GlobalHotkeyInfo> hotkeys = [.. plugin.RegisterHotkeys().Cast<GlobalHotkeyInfo>()];
        Assert.Equal(3, hotkeys.Count);
        Assert.All(hotkeys, hk => Assert.Equal(default, hk.DefaultHotkey));
        Assert.Equal("Calc", hotkeys[0].Name);
        Assert.Equal("Query: g", hotkeys[1].Name);
        Assert.Equal("Settings", hotkeys[2].Name);

        // Live edits update HotkeyInfo Name & Description
        entry2.Name = "Google";
        Assert.Equal("Google", hotkeys[1].Name);

        entry2.Query = "google ";
        Assert.Equal("Opens Flow Launcher with query: google ", hotkeys[1].Description);

        // Triggering when window is hidden shows window and sets query
        api.MainWindowVisible = false;
        await hotkeys[1].ExecuteAsync();
        Assert.Equal(1, api.ShowMainWindowCalls);
        Assert.Equal("google ", api.LastChangedQuery);

        // Triggering when window is already visible sets query without re-showing
        api.MainWindowVisible = true;
        await hotkeys[0].ExecuteAsync();
        Assert.Equal(1, api.ShowMainWindowCalls);
        Assert.Equal("calc ", api.LastChangedQuery);

        await plugin.DisposeAsync();
    }

    [Fact]
    public async Task SettingsViewModel_AddAndRemoveQueryHotkey_DynamicallyRegistersAndUnregisters()
    {
        MagicQuerySettings settings = new();
        FakePublicAPI api = new(settings);
        MagicQueryMain plugin = new();
        PluginMetadata metadata = new()
        {
            ID = PluginMetadataDefinition.Metadata.ID,
            Name = "Magic Query",
            Author = "Test",
            Version = "1.0.0",
            Description = "Test",
            ActionKeywords = [],
            IcoPath = "test.png",
            Plugin = plugin
        };

        await plugin.InitAsync(new PluginInitContext
        {
            API = api,
            CurrentPluginMetadata = metadata,
            Logger = new Logger<MagicQueryMain>(NullLoggerFactory.Instance)
        });

        plugin.ViewModel.AddQueryHotkeyCommand.Execute(null);

        Assert.Single(settings.QueryHotkeys);
        QueryHotkey added = settings.QueryHotkeys[0];
        Assert.Single(api.RegisteredHotkeys);
        var (registeredPluginId, registeredInfo) = api.RegisteredHotkeys[0];
        Assert.Equal(metadata.ID, registeredPluginId);
        Assert.Equal(added.GetHotkeyId(metadata.ID), registeredInfo.Id);
        Assert.Equal(1, api.SaveSettingsCalls);

        // Editing the newly added entry updates its registered HotkeyInfo live
        added.Name = "Web";
        added.Query = "g ";
        Assert.Equal("Web", registeredInfo.Name);
        Assert.Equal("Opens Flow Launcher with query: g ", registeredInfo.Description);

        // Triggering the dynamically registered hotkey works immediately
        await ((GlobalHotkeyInfo)registeredInfo).ExecuteAsync();
        Assert.Equal(1, api.ShowMainWindowCalls);
        Assert.Equal("g ", api.LastChangedQuery);

        // Removing unregisters with removeSavedBinding: true and saves settings
        plugin.ViewModel.RemoveQueryHotkeyCommand.Execute(added);
        Assert.Empty(settings.QueryHotkeys);
        Assert.Single(api.UnregisteredHotkeys);
        Assert.Equal((registeredInfo.Id, true), api.UnregisteredHotkeys[0]);
        Assert.Equal(2, api.SaveSettingsCalls);

        await plugin.DisposeAsync();
    }

    private sealed class FakePublicAPI(MagicQuerySettings settings) : IPublicAPI
    {
        public bool MainWindowVisible { get; set; }
        public int ShowMainWindowCalls { get; private set; }
        public string? LastChangedQuery { get; private set; }
        public int SaveSettingsCalls { get; private set; }
        public List<(string PluginId, HotkeyInfo Info)> RegisteredHotkeys { get; } = [];
        public List<(string HotkeyId, bool RemoveSavedBinding)> UnregisteredHotkeys { get; } = [];

        public IImageLoader ImageLoader => throw new NotImplementedException();
        public IStringMatcher StringMatcher => throw new NotImplementedException();

        public void ChangeQuery(string query, bool requery = false) => LastChangedQuery = query;
        public void ShowMainWindow()
        {
            ShowMainWindowCalls++;
            MainWindowVisible = true;
        }
        public void HideMainWindow() => MainWindowVisible = false;
        public bool IsMainWindowVisible() => MainWindowVisible;

        public T LoadSettingJsonStorage<T>() where T : class, new() => (T)(object)settings;
        public void SaveSettingJsonStorage<T>() where T : class, new() => SaveSettingsCalls++;

        public void RegisterHotkey(string pluginId, HotkeyInfo hotkeyInfo) =>
            RegisteredHotkeys.Add((pluginId, hotkeyInfo));

        public void UnregisterHotkey(string hotkeyId, bool removeSavedBinding = false) =>
            UnregisteredHotkeys.Add((hotkeyId, removeSavedBinding));

        public void RestartApp() => throw new NotImplementedException();
        public void CopyToClipboard(string text, bool directCopy = false, bool showDefaultNotification = true) => throw new NotImplementedException();
        public void SaveAppAllSettings() => throw new NotImplementedException();
        public void SavePluginSettings() => throw new NotImplementedException();
        public void ShowMsgError(string title, string subTitle = "") => throw new NotImplementedException();
        public void ShowMsgErrorWithButton(string title, string buttonText, Action buttonAction, string subTitle = "") => throw new NotImplementedException();
        public void ShowMsg(string title, string subTitle = "", string iconPath = "") => throw new NotImplementedException();
        public void ShowMsg(string title, string subTitle, string iconPath, bool useMainWindowAsOwner = true) => throw new NotImplementedException();
        public void ShowMsgWithButton(string title, string buttonText, Action buttonAction, string subTitle = "", string iconPath = "") => throw new NotImplementedException();
        public void ShowMsgWithButton(string title, string buttonText, Action buttonAction, string subTitle, string iconPath, bool useMainWindowAsOwner = true) => throw new NotImplementedException();
        public void OpenSettingDialog() => throw new NotImplementedException();
        public IReadOnlyList<PluginMetadata> GetAllPlugins() => throw new NotImplementedException();
        public IReadOnlyList<PluginMetadata> GetAllInitializedPlugins(bool includeFailed) => throw new NotImplementedException();
        public void AddActionKeyword(string pluginId, string newActionKeyword) => throw new NotImplementedException();
        public void RemoveActionKeyword(string pluginId, string oldActionKeyword) => throw new NotImplementedException();
        public bool ActionKeywordAssigned(string actionKeyword) => throw new NotImplementedException();
        public void ReQuery(bool reselect = true) => throw new NotImplementedException();
        public void SavePluginCaches() => throw new NotImplementedException();
        public Task<T> LoadCacheBinaryStorageAsync<T>(string cacheName, string cacheDirectory, T defaultData) where T : class, new() => throw new NotImplementedException();
        public void SaveCacheBinaryStorage<T>(string cacheName, string cacheDirectory) where T : class, new() => throw new NotImplementedException();
    }
}

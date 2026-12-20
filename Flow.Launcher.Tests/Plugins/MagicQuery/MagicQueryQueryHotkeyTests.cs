using Flow.Launcher.Plugin.MagicQuery;
using Flow.Launcher.Plugin.MagicQuery.Settings;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.Tests.TestUtilities;
using MagicQueryMain = Flow.Launcher.Plugin.MagicQuery.Main;
using MagicQuerySettings = Flow.Launcher.Plugin.MagicQuery.Settings.Settings;

namespace Flow.Launcher.Tests.Plugins.MagicQuery;

public class MagicQueryQueryHotkeyTests
{
    private static async Task<(MagicQueryMain Plugin, FakePublicAPI Api, PluginMetadata Metadata)> CreateInitializedPluginAsync(
        MagicQuerySettings settings)
    {
        FakePublicAPI api = new();
        api.RegisterSettings(settings);

        MagicQueryMain plugin = new();
        PluginMetadata metadata = TestFactory.CreateMetadata(
            id: PluginMetadataDefinition.Metadata.ID,
            name: "Magic Query",
            plugin: plugin,
            actionKeywords: []);

        await plugin.InitAsync(TestFactory.CreateInitContext(api, metadata));
        return (plugin, api, metadata);
    }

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

        var (plugin, api, _) = await CreateInitializedPluginAsync(settings);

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
        var (plugin, api, metadata) = await CreateInitializedPluginAsync(settings);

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
}

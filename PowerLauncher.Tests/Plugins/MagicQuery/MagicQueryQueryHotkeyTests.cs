using PowerLauncher.Plugin.MagicQuery;
using PowerLauncher.Plugin.MagicQuery.Settings;
using PowerLauncher.PluginSDK.Hotkeys;
using PowerLauncher.PluginSDK.Plugins;
using PowerLauncher.Tests.TestUtilities;
using MagicQueryMain = PowerLauncher.Plugin.MagicQuery.Main;
using MagicQuerySettings = PowerLauncher.Plugin.MagicQuery.Settings.Settings;

namespace PowerLauncher.Tests.Plugins.MagicQuery;

public class MagicQueryQueryHotkeyTests
{
    private static async Task<(MagicQueryMain Plugin, FakeLauncherAPI Launcher, FakeStorageAPI Storage, FakeHotkeyAPI Hotkeys, PluginMetadata Metadata)> CreateInitializedPluginAsync(
        MagicQuerySettings settings)
    {
        FakeLauncherAPI launcher = new();
        FakeStorageAPI storage = new FakeStorageAPI().WithSettings(settings);
        FakeHotkeyAPI hotkeys = new();

        MagicQueryMain plugin = new();
        PluginMetadata metadata = TestFactory.CreateMetadata(
            id: PluginMetadataDefinition.Metadata.ID,
            name: "Magic Query",
            plugin: plugin,
            actionKeywords: []);

        await plugin.InitAsync(TestFactory.CreateInitContext(
            metadata: metadata,
            launcher: launcher,
            storage: storage,
            hotkeys: hotkeys));
        return (plugin, launcher, storage, hotkeys, metadata);
    }

    [Fact]
    public void QueryHotkey_DisplayNameAndDescription_UseFallbacks()
    {
        QueryHotkey empty = new();
        Assert.Equal("Custom Query", empty.GetDisplayName());
        Assert.Equal("Set a query to open PowerLauncher with.", empty.GetDisplayDescription());

        QueryHotkey queryOnly = new() { Query = "calc " };
        Assert.Equal("Query: calc", queryOnly.GetDisplayName());
        Assert.Equal("Opens PowerLauncher with query: calc ", queryOnly.GetDisplayDescription());

        QueryHotkey named = new() { Name = "  Calculator  ", Query = "calc " };
        Assert.Equal("Calculator", named.GetDisplayName());
        Assert.Equal("Opens PowerLauncher with query: calc ", named.GetDisplayDescription());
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

        var (plugin, launcher, _, _, _) = await CreateInitializedPluginAsync(settings);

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
        Assert.Equal("Opens PowerLauncher with query: google ", hotkeys[1].Description);

        // Triggering when window is hidden shows window and sets query
        launcher.IsLauncherWindowVisible = false;
        await hotkeys[1].ExecuteAsync();
        Assert.Equal(1, launcher.ShowLauncherWindowCalls);
        Assert.Equal("google ", launcher.LastChangedQuery);

        // Triggering when window is already visible sets query without re-showing
        launcher.IsLauncherWindowVisible = true;
        await hotkeys[0].ExecuteAsync();
        Assert.Equal(1, launcher.ShowLauncherWindowCalls);
        Assert.Equal("calc ", launcher.LastChangedQuery);

        await plugin.DisposeAsync();
    }

    [Fact]
    public async Task SettingsViewModel_AddAndRemoveQueryHotkey_DynamicallyRegistersAndUnregisters()
    {
        MagicQuerySettings settings = new();
        var (plugin, launcher, storage, hotkeys, metadata) = await CreateInitializedPluginAsync(settings);

        plugin.ViewModel.AddQueryHotkeyCommand.Execute(null);

        Assert.Single(settings.QueryHotkeys);
        QueryHotkey added = settings.QueryHotkeys[0];
        Assert.Single(hotkeys.RegisteredHotkeys);
        var (registeredPluginId, registeredInfo) = hotkeys.RegisteredHotkeys[0];
        Assert.Equal(metadata.ID, registeredPluginId);
        Assert.Equal(added.GetHotkeyId(metadata.ID), registeredInfo.Id);
        Assert.Equal(1, storage.SaveSettingsCalls);

        // Editing the newly added entry updates its registered HotkeyInfo live
        added.Name = "Web";
        added.Query = "g ";
        Assert.Equal("Web", registeredInfo.Name);
        Assert.Equal("Opens PowerLauncher with query: g ", registeredInfo.Description);

        // Triggering the dynamically registered hotkey works immediately
        await ((GlobalHotkeyInfo)registeredInfo).ExecuteAsync();
        Assert.Equal(1, launcher.ShowLauncherWindowCalls);
        Assert.Equal("g ", launcher.LastChangedQuery);

        // Removing unregisters with removeSavedBinding: true and saves settings
        plugin.ViewModel.RemoveQueryHotkeyCommand.Execute(added);
        Assert.Empty(settings.QueryHotkeys);
        Assert.Single(hotkeys.UnregisteredHotkeys);
        Assert.Equal((registeredInfo.Id, true), hotkeys.UnregisteredHotkeys[0]);
        Assert.Equal(2, storage.SaveSettingsCalls);

        await plugin.DisposeAsync();
    }
}

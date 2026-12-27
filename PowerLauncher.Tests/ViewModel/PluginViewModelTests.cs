using PowerLauncher.Core.Hotkeys;
using PowerLauncher.Core.Plugin;
using PowerLauncher.PluginSDK.Hotkeys;
using PowerLauncher.PluginSDK.Plugins;
using PowerLauncher.PluginSDK.Plugins.Interfaces;
using PowerLauncher.Settings.Pages;
using PowerLauncher.Tests.TestUtilities;
using PowerLauncher.ViewModel;
using Microsoft.Extensions.Logging.Abstractions;
using System.Windows.Controls;

namespace PowerLauncher.Tests.ViewModel;

public class PluginViewModelTests
{
    private sealed class NoOpGlobalHotkeyService : IGlobalHotkeyService
    {
        public event Action<Hotkey>? OnHotkeyTriggered { add { } remove { } }
        public event Action<Hotkey>? OnHotkeyRecorded { add { } remove { } }
        public void Initialize() { }
        public void SetRegisteredHotkeys(IReadOnlyCollection<Hotkey> hotkeys) { }
        public void SetRecordingMode(bool recording) { }
        public void SetPaused(bool paused) { }
        public void SetIgnoreHotkeysOnFullscreen(bool ignore) { }
        public void Dispose() { }
    }

    private sealed class ThrowingSettingPlugin : IPlugin, ISettingProvider
    {
        public ValueTask InitAsync(PluginInitContext context) => ValueTask.CompletedTask;
        public Control CreateSettingPanel() => throw new InvalidOperationException("panel failed");
    }

    [Fact]
    public void RefreshesHotkeysOnHotkeysChanged_AndUnsubscribesOnDispose()
    {
        FakeSettingsAPI settings = new();
        using HotkeyManager manager = new(new(NullLoggerFactory.Instance), settings, new NoOpGlobalHotkeyService());

        PluginMetadata plugin = TestFactory.CreateMetadata("p1", "Plugin 1");
        PluginMetadata otherPlugin = TestFactory.CreateMetadata("p2", "Plugin 2");
        PluginManager pluginManager = new(NullLoggerFactory.Instance, [plugin, otherPlugin], manager);

        using PluginViewModel vm = new(
            new(NullLoggerFactory.Instance),
            new FakeImageLoader(),
            manager,
            pluginManager,
            plugin,
            new PowerLauncher.Core.UserSettings.Plugin
            {
                ID = plugin.ID,
                Name = plugin.Name,
                Version = plugin.Version,
                ActionKeywords = []
            });

        Assert.False(vm.HasHotkeys);
        Assert.Empty(vm.Hotkeys);

        GlobalHotkeyInfo hk1 = new() { Id = "p1.h1", Name = "First", DefaultHotkey = default };
        GlobalHotkeyInfo otherHk = new() { Id = "p2.h1", Name = "Other", DefaultHotkey = default };

        manager.RegisterHotkey(hk1, plugin);
        Assert.True(vm.HasHotkeys);
        Assert.Same(hk1, Assert.Single(vm.Hotkeys));

        manager.RegisterHotkey(otherHk, otherPlugin);
        Assert.Single(vm.Hotkeys);

        manager.UnregisterHotkey(hk1.Id, removeSavedBinding: true);
        Assert.False(vm.HasHotkeys);
        Assert.Empty(vm.Hotkeys);

        vm.Dispose();
        GlobalHotkeyInfo hk2 = new() { Id = "p1.h2", Name = "Second", DefaultHotkey = default };
        manager.RegisterHotkey(hk2, plugin);
        Assert.Empty(vm.Hotkeys);
    }

    [Fact]
    public void StateAndSettingsSync_AndTryCreateSettingPanelCatchesExceptions()
    {
        FakeSettingsAPI settings = new();
        using HotkeyManager manager = new(new(NullLoggerFactory.Instance), settings, new NoOpGlobalHotkeyService());

        PluginMetadata plugin = TestFactory.CreateMetadata(
            id: "p1",
            name: "Plugin 1",
            plugin: new ThrowingSettingPlugin(),
            actionKeywords: ["kw1", "kw2"]);
        PowerLauncher.Core.UserSettings.Plugin pluginSettings = new()
        {
            ID = plugin.ID,
            Name = plugin.Name,
            Version = plugin.Version,
            ActionKeywords = ["kw1", "kw2"]
        };

        PluginManager pluginManager = new(NullLoggerFactory.Instance, [plugin], manager);

        using PluginViewModel vm = new(
            new(NullLoggerFactory.Instance),
            new FakeImageLoader(),
            manager,
            pluginManager,
            plugin,
            pluginSettings);

        Assert.True(vm.HasActionKeywords);
        Assert.True(vm.HasSpecificActionKeywords);
        Assert.False(vm.IsGlobalQueryEnabled);
        Assert.Equal("kw1 kw2", vm.ActionKeywordsText);

        plugin.GlobalQueryEnabled = true;
        plugin.ActionKeywords.Clear();
        vm.OnActionKeywordsTextChanged();
        Assert.True(vm.HasActionKeywords);
        Assert.False(vm.HasSpecificActionKeywords);
        Assert.True(vm.IsGlobalQueryEnabled);
        Assert.Equal(string.Empty, vm.ActionKeywordsText);

        Assert.Equal(0, vm.Priority);
        vm.Priority = 3;
        Assert.Equal(3, plugin.Priority);
        Assert.Equal(3, pluginSettings.Priority);

        Assert.True(vm.CanConfigure);
        Assert.True(vm.HasCustomSettings);
        Assert.Contains(plugin.Version, vm.MetadataSummary);

        vm.PluginState = false;
        Assert.True(plugin.Disabled);
        Assert.True(pluginSettings.Disabled);
        Assert.False(vm.CanConfigure);

        Assert.Null(vm.TryCreateSettingPanel());
    }

    [Fact]
    public void SettingsPluginsViewModel_DrillInAndBackNavigation()
    {
        FakeSettingsAPI settings = new();
        using HotkeyManager manager = new(new(NullLoggerFactory.Instance), settings, new NoOpGlobalHotkeyService());

        PluginMetadata plugin = TestFactory.CreateMetadata("p1", "Alpha Plugin");
        settings.PluginSettings.Plugins[plugin.ID] = new PowerLauncher.Core.UserSettings.Plugin
        {
            ID = plugin.ID,
            Name = plugin.Name,
            Version = plugin.Version,
            ActionKeywords = []
        };
        PluginManager pluginManager = new(NullLoggerFactory.Instance, [plugin], manager);

        using SettingsPluginsViewModel vm = new(
            NullLoggerFactory.Instance,
            settings,
            new FakeImageLoader(),
            pluginManager,
            manager);

        PluginViewModel item = Assert.Single(vm.Plugins);
        Assert.False(vm.IsShowingDetail);
        Assert.Null(vm.SelectedPlugin);

        vm.OpenPluginCommand.Execute(item);
        Assert.True(vm.IsShowingDetail);
        Assert.Same(item, vm.SelectedPlugin);

        vm.BackToPluginsCommand.Execute(null);
        Assert.False(vm.IsShowingDetail);
        Assert.Null(vm.SelectedPlugin);

        vm.OpenPluginCommand.Execute(item);
        vm.OnNavigatedTo();
        Assert.False(vm.IsShowingDetail);
        Assert.Null(vm.SelectedPlugin);
    }
}

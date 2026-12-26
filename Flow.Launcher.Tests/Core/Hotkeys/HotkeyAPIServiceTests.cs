using System.Windows.Input;
using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.Tests.TestUtilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flow.Launcher.Tests.Core.Hotkeys;

public class HotkeyAPIServiceTests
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

    [Fact]
    public async Task RegisterAndUnregister_DelegatesToHotkeyManagerAndNotifiesOnConflict()
    {
        FakeSettingsAPI settings = new();
        using HotkeyManager hotkeyManager = new(new(NullLoggerFactory.Instance), settings, new NoOpGlobalHotkeyService());
        PluginMetadata plugin = TestFactory.CreateMetadata("p1", "Plugin 1");
        await using PluginManager pluginManager = new(NullLoggerFactory.Instance, [plugin], hotkeyManager);
        FakeNotificationAPI notifications = new();

        HotkeyAPIService service = new(pluginManager, hotkeyManager, notifications);

        Hotkey sharedBinding = new(Key.K, ModifierKeys.Control | ModifierKeys.Alt);
        GlobalHotkeyInfo first = new() { Id = "p1.first", Name = "First", DefaultHotkey = sharedBinding };
        GlobalHotkeyInfo conflicting = new() { Id = "p1.second", Name = "Second", DefaultHotkey = sharedBinding };

        service.Register(plugin.ID, first);
        Assert.Empty(notifications.Messages);
        Assert.Single(hotkeyManager.GetPluginHotkeys(plugin.ID));

        service.Register(plugin.ID, conflicting);
        Assert.Single(notifications.Messages);
        Assert.Equal("Hotkey Conflict", notifications.Messages[0].Title);
        Assert.Contains("Plugin 1", notifications.Messages[0].SubTitle);

        service.Unregister(first.Id, removeSavedBinding: true);
        service.Unregister(conflicting.Id, removeSavedBinding: true);
        Assert.Empty(hotkeyManager.GetPluginHotkeys(plugin.ID));
    }

    [Fact]
    public async Task Register_UnknownPluginId_ThrowsKeyNotFoundException()
    {
        FakeSettingsAPI settings = new();
        using HotkeyManager hotkeyManager = new(new(NullLoggerFactory.Instance), settings, new NoOpGlobalHotkeyService());
        await using PluginManager pluginManager = new(NullLoggerFactory.Instance, [], hotkeyManager);
        HotkeyAPIService service = new(pluginManager, hotkeyManager, new FakeNotificationAPI());

        GlobalHotkeyInfo hotkey = new() { Id = "unknown.hk", Name = "Unknown", DefaultHotkey = default };
        Assert.Throws<KeyNotFoundException>(() => service.Register("does-not-exist", hotkey));
    }

    [Fact]
    public async Task GetHotkeyAndTryResolveNavigation_TrackCoreAndExtraHotkeys()
    {
        FakeSettingsAPI settings = new();
        using HotkeyManager hotkeyManager = new(new(NullLoggerFactory.Instance), settings, new NoOpGlobalHotkeyService());
        await using PluginManager pluginManager = new(NullLoggerFactory.Instance, [], hotkeyManager);
        HotkeyAPIService service = new(pluginManager, hotkeyManager, new FakeNotificationAPI());

        Assert.Equal(new Hotkey(Key.F1), service.GetHotkey(CoreHotkeyIds.TogglePreviewId));
        Assert.Equal(default, service.GetHotkey(CoreHotkeyIds.SelectNextResultId));
        Assert.Equal(default, service.GetHotkey("non-existent-id"));

        Assert.True(service.TryResolveNavigation(new Hotkey(Key.Down), out NavigationAction builtIn, out bool isFixed));
        Assert.Equal(NavigationAction.SelectNext, builtIn);
        Assert.True(isFixed);

        Hotkey customNext = new(Key.J, ModifierKeys.Control);
        Assert.True(hotkeyManager.UpdateHotkey(CoreHotkeyIds.SelectNextResultId, customNext, out _));
        Assert.Equal(customNext, service.GetHotkey(CoreHotkeyIds.SelectNextResultId));

        Assert.True(service.TryResolveNavigation(customNext, out NavigationAction extra, out bool extraIsFixed));
        Assert.Equal(NavigationAction.SelectNext, extra);
        Assert.False(extraIsFixed);
    }
}

using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.Settings.Pages;
using Flow.Launcher.Tests.TestUtilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flow.Launcher.Tests.Settings;

public class SettingsHotkeyViewModelTests
{
    private static (HotkeyManager Manager, FakeSettingsAPI Settings) CreateManager()
    {
        FakeSettingsAPI settings = new();
        Logger<HotkeyManager> logger = new(NullLoggerFactory.Instance);
        return (new HotkeyManager(logger, settings, new FakeGlobalHotkeyService()), settings);
    }

    private sealed class FakeGlobalHotkeyService : IGlobalHotkeyService
    {
#pragma warning disable CS0067
        public event Action<Hotkey>? OnHotkeyTriggered;
        public event Action<Hotkey>? OnHotkeyRecorded;
#pragma warning restore CS0067
        public void Initialize() { }
        public void SetRegisteredHotkeys(IReadOnlyCollection<Hotkey> hotkeys) { }
        public void SetIgnoreHotkeysOnFullscreen(bool ignore) { }
        public void SetRecordingMode(bool recording) { }
        public void SetPaused(bool paused) { }
        public void Dispose() { }
    }

    [Fact]
    public void Constructor_IncludesEveryCoreHotkeyExactlyOnce()
    {
        (HotkeyManager manager, FakeSettingsAPI settings) = CreateManager();
        using HotkeyManager _ = manager;
        SettingsHotkeyViewModel vm = new(manager, settings);

        Assert.Same(settings, vm.Settings);

        string[] expectedGlobalIds = [.. manager.GetCoreGlobalHotkeys().Select(h => h.Id)];
        string[] actualGlobalIds = [.. vm.GlobalHotkeys.SelectMany(GetIds)];
        Assert.Equal(expectedGlobalIds, actualGlobalIds);
        Assert.All(vm.GlobalHotkeys, item => Assert.False(item.IsGrouped));

        HashSet<string> expectedAppIds = [.. manager.GetCoreAppHotkeys().Select(h => h.Id)];
        List<string> actualAppIds = [.. vm.AppHotkeys.Concat(vm.NavigationHotkeys).SelectMany(GetIds)];
        Assert.Equal(expectedAppIds.Count, actualAppIds.Count);
        Assert.Equal(expectedAppIds, actualAppIds.ToHashSet(StringComparer.Ordinal));
    }

    private static IEnumerable<string> GetIds(HotkeySettingItem item)
    {
        foreach (HotkeyControlItem control in item.Controls)
        {
            if (control.HotkeyInfo is not null)
                yield return control.HotkeyInfo.Id;
        }
    }
}

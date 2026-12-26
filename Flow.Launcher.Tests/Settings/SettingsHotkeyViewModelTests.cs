using System.Windows.Input;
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

    [Fact]
    public void Constructor_GroupsAppHotkeysAndBuildsNavigationRowsWithBuiltInAndExtraControls()
    {
        (HotkeyManager manager, FakeSettingsAPI settings) = CreateManager();
        using HotkeyManager _ = manager;
        SettingsHotkeyViewModel vm = new(manager, settings);

        Assert.Equal(6, vm.AppHotkeys.Count);
        Assert.Equal(11, vm.NavigationHotkeys.Count);

        AssertGroup(vm.AppHotkeys, (DefaultHotkeys.DecreaseWindowWidthId, "Decrease"), (DefaultHotkeys.IncreaseWindowWidthId, "Increase"));
        AssertGroup(vm.AppHotkeys, (DefaultHotkeys.DecreaseMaxResultsId, "Decrease"), (DefaultHotkeys.IncreaseMaxResultsId, "Increase"));

        HotkeySettingItem copyRow = Assert.Single(vm.AppHotkeys, i => i.Controls.Any(c => c.HotkeyInfo?.Id == DefaultHotkeys.CopyAlternativeId));
        Assert.True(copyRow.IsGrouped);
        Assert.Equal(2, copyRow.Controls.Count);
        Assert.Null(copyRow.Controls[0].HotkeyInfo);
        Assert.Equal(new Hotkey(Key.C, ModifierKeys.Control), copyRow.Controls[0].StaticHotkey);
        Assert.Equal("File / Text", copyRow.Controls[0].Label);
        Assert.False(copyRow.Controls[0].HasLeadingSeparator);
        Assert.Equal("Plain text", copyRow.Controls[1].Label);
        Assert.True(copyRow.Controls[1].HasLeadingSeparator);

        foreach (HotkeySettingItem navRow in vm.NavigationHotkeys)
        {
            Assert.True(navRow.IsGrouped);
            Assert.Equal(2, navRow.Controls.Count);
            Assert.Null(navRow.Controls[0].HotkeyInfo);
            Assert.True(navRow.Controls[0].StaticHotkey?.IsValid);
            Assert.Equal("Built-in", navRow.Controls[0].Label);
            Assert.False(navRow.Controls[0].HasLeadingSeparator);
            Assert.NotNull(navRow.Controls[1].HotkeyInfo);
            Assert.Equal("Extra", navRow.Controls[1].Label);
            Assert.True(navRow.Controls[1].HasLeadingSeparator);
        }
    }

    private static IEnumerable<string> GetIds(HotkeySettingItem item)
    {
        foreach (HotkeyControlItem control in item.Controls)
        {
            if (control.HotkeyInfo is not null)
                yield return control.HotkeyInfo.Id;
        }
    }

    private static void AssertGroup(
        IReadOnlyList<HotkeySettingItem> items,
        params (string Id, string Label)[] expectedMembers)
    {
        HotkeySettingItem row = Assert.Single(items, i => i.Primary.HotkeyInfo?.Id == expectedMembers[0].Id);
        Assert.True(row.IsGrouped);
        Assert.Equal(expectedMembers.Length, row.Controls.Count);

        for (int i = 0; i < expectedMembers.Length; i++)
        {
            Assert.NotNull(row.Controls[i].HotkeyInfo);
            Assert.Equal(expectedMembers[i].Id, row.Controls[i].HotkeyInfo!.Id);
            Assert.Equal(expectedMembers[i].Label, row.Controls[i].Label);
            Assert.Equal(i > 0, row.Controls[i].HasLeadingSeparator);
        }
    }
}

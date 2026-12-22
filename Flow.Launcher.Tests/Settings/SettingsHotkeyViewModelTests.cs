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
        Assert.All(vm.GlobalHotkeys, item => Assert.False(item.IsPaired));

        HashSet<string> expectedAppIds = [.. manager.GetCoreAppHotkeys().Select(h => h.Id)];
        List<string> actualAppIds = [.. vm.AppHotkeys.SelectMany(GetIds)];
        Assert.Equal(expectedAppIds.Count, actualAppIds.Count);
        Assert.Equal(expectedAppIds, actualAppIds.ToHashSet(StringComparer.Ordinal));
    }

    [Fact]
    public void Constructor_GroupsRelatedAppHotkeysInOrder()
    {
        (HotkeyManager manager, FakeSettingsAPI settings) = CreateManager();
        using HotkeyManager _ = manager;
        SettingsHotkeyViewModel vm = new(manager, settings);

        Assert.Equal(12, vm.AppHotkeys.Count);

        AssertPair(vm.AppHotkeys, DefaultHotkeys.SelectPreviousResultId, "Previous", DefaultHotkeys.SelectNextResultId, "Next");
        AssertPair(vm.AppHotkeys, DefaultHotkeys.SelectPreviousPageId, "Previous", DefaultHotkeys.SelectNextPageId, "Next");
        AssertPair(vm.AppHotkeys, DefaultHotkeys.SelectFirstResultId, "First", DefaultHotkeys.SelectLastResultId, "Last");
        AssertPair(vm.AppHotkeys, DefaultHotkeys.HideContextMenuId, "Close", DefaultHotkeys.ShowContextMenuId, "Open");
        AssertPair(vm.AppHotkeys, DefaultHotkeys.DecreaseWindowWidthId, "Decrease", DefaultHotkeys.IncreaseWindowWidthId, "Increase");
        AssertPair(vm.AppHotkeys, DefaultHotkeys.DecreaseMaxResultsId, "Decrease", DefaultHotkeys.IncreaseMaxResultsId, "Increase");

        HotkeySettingItem copyRow = Assert.Single(vm.AppHotkeys, i => i.Secondary?.HotkeyInfo?.Id == DefaultHotkeys.CopyAlternativeId);
        Assert.True(copyRow.IsPaired);
        Assert.Null(copyRow.Primary.HotkeyInfo);
        Assert.Equal(new Hotkey(Key.C, ModifierKeys.Control), copyRow.Primary.StaticHotkey);
        Assert.Equal("File / Text", copyRow.Primary.Label);
        Assert.Equal("Plain text", copyRow.Secondary!.Label);
    }

    private static IEnumerable<string> GetIds(HotkeySettingItem item)
    {
        if (item.Primary.HotkeyInfo is not null)
            yield return item.Primary.HotkeyInfo.Id;
        if (item.Secondary?.HotkeyInfo is not null)
            yield return item.Secondary.HotkeyInfo.Id;
    }

    private static void AssertPair(
        IReadOnlyList<HotkeySettingItem> items,
        string primaryId,
        string primaryLabel,
        string secondaryId,
        string secondaryLabel)
    {
        HotkeySettingItem row = Assert.Single(items, i => i.Primary.HotkeyInfo?.Id == primaryId);
        Assert.True(row.IsPaired);
        Assert.Equal(primaryLabel, row.Primary.Label);
        Assert.NotNull(row.Secondary);
        Assert.NotNull(row.Secondary.HotkeyInfo);
        Assert.Equal(secondaryId, row.Secondary.HotkeyInfo.Id);
        Assert.Equal(secondaryLabel, row.Secondary.Label);
    }
}

using System.Windows;
using System.Windows.Input;
using PowerLauncher.AdminHelper.IPC;
using PowerLauncher.Core.Hotkeys;
using PowerLauncher.Core.Plugin;
using PowerLauncher.Core.UserSettings;
using PowerLauncher.PluginSDK;
using PowerLauncher.PluginSDK.Hotkeys;
using PowerLauncher.PluginSDK.Logging;
using PowerLauncher.PluginSDK.Plugins;
using PowerLauncher.PluginSDK.Plugins.Interfaces;
using PowerLauncher.Tests.TestUtilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace PowerLauncher.Tests.Core.Hotkeys;

public class HotkeyManagerTests
{
    private static (HotkeyManager Manager, FakeSettingsAPI Settings, FakeGlobalHotkeyService GlobalService) CreateManager(
        FakeSettingsAPI? settings = null)
    {
        settings ??= new FakeSettingsAPI();
        FakeGlobalHotkeyService globalService = new();
        Logger<HotkeyManager> logger = new(NullLoggerFactory.Instance);
        HotkeyManager manager = new(logger, settings, globalService);
        return (manager, settings, globalService);
    }

    private static PluginMetadata CreatePluginMetadata(string id, string name, IPlugin plugin, bool disabled = false) => new()
    {
        ID = id,
        Name = name,
        Author = "Test",
        Version = "1.0.0",
        Description = "Test",
        ActionKeywords = [],
        GlobalQueryEnabled = true,
        IcoPath = "test.png",
        Plugin = plugin,
        Disabled = disabled
    };

    [Fact]
    public void Hotkey_DisplayFormatting_ProducesFriendlyKeyLabels()
    {
        Hotkey ctrlShiftEnter = new(Key.Return, ModifierKeys.Control | ModifierKeys.Shift);
        Assert.Equal(["Ctrl", "Shift", "Enter"], ctrlShiftEnter.ToDisplayParts());
        Assert.Equal("Ctrl+Shift+Enter", ctrlShiftEnter.ToDisplayString());

        Hotkey bracket = new(Key.OemOpenBrackets, ModifierKeys.Control);
        Assert.Equal(["Ctrl", "["], bracket.ToDisplayParts());

        Hotkey digit = new(Key.D5, ModifierKeys.Alt);
        Assert.Equal(["Alt", "5"], digit.ToDisplayParts());

        Hotkey winOnly = new(Key.None, ModifierKeys.Windows);
        Assert.Equal(["Win"], winOnly.ToDisplayParts());
    }

    [Theory]
    [InlineData("Ctrl+0", false)]
    [InlineData("0", false)]
    [InlineData("44", false)]
    [InlineData("Ctrl+-1", false)]
    [InlineData("Ctrl+D0", true)]
    [InlineData("Ctrl+A", true)]
    public void Hotkey_TryParse_RejectsRawNumericKeyValues(string input, bool expectedValid)
    {
        bool parsed = Hotkey.TryParse(input, out Hotkey hotkey);
        Assert.Equal(expectedValid, parsed);
        if (expectedValid)
            Assert.True(hotkey.IsValid);
    }

    [Theory]
    [InlineData(Key.A, ModifierKeys.None, false)]
    [InlineData(Key.A, ModifierKeys.Shift, false)]
    [InlineData(Key.Space, ModifierKeys.None, false)]
    [InlineData(Key.Back, ModifierKeys.None, false)]
    [InlineData(Key.D1, ModifierKeys.None, false)]
    [InlineData(Key.C, ModifierKeys.Control, false)]
    [InlineData(Key.V, ModifierKeys.Control, false)]
    [InlineData(Key.A, ModifierKeys.Control, false)]
    [InlineData(Key.Z, ModifierKeys.Control, false)]
    [InlineData(Key.Back, ModifierKeys.Control, false)]
    [InlineData(Key.Left, ModifierKeys.Control, false)]
    [InlineData(Key.Right, ModifierKeys.Control, false)]
    [InlineData(Key.Left, ModifierKeys.Shift, false)]
    [InlineData(Key.Home, ModifierKeys.Shift, false)]
    [InlineData(Key.End, ModifierKeys.Shift, false)]
    [InlineData(Key.Left, ModifierKeys.Control | ModifierKeys.Shift, false)]
    [InlineData(Key.Right, ModifierKeys.Control | ModifierKeys.Shift, false)]
    [InlineData(Key.None, ModifierKeys.Control, false)]
    [InlineData(Key.F1, ModifierKeys.None, true)]
    [InlineData(Key.Tab, ModifierKeys.None, true)]
    [InlineData(Key.Tab, ModifierKeys.Shift, true)]
    [InlineData(Key.Return, ModifierKeys.None, false)]
    [InlineData(Key.Escape, ModifierKeys.None, false)]
    [InlineData(Key.Down, ModifierKeys.None, false)]
    [InlineData(Key.Up, ModifierKeys.None, false)]
    [InlineData(Key.Left, ModifierKeys.None, false)]
    [InlineData(Key.Right, ModifierKeys.None, false)]
    [InlineData(Key.Right, ModifierKeys.Shift, false)]
    [InlineData(Key.Home, ModifierKeys.None, false)]
    [InlineData(Key.End, ModifierKeys.None, false)]
    [InlineData(Key.PageUp, ModifierKeys.None, false)]
    [InlineData(Key.PageDown, ModifierKeys.None, false)]
    [InlineData(Key.Return, ModifierKeys.Control, true)]
    [InlineData(Key.C, ModifierKeys.Control | ModifierKeys.Shift, true)]
    [InlineData(Key.K, ModifierKeys.Alt, true)]
    public void Hotkey_IsSafeForAppOrResultHotkey_ProtectsQueryBox(Key key, ModifierKeys modifiers, bool expectedSafe)
    {
        Hotkey hotkey = new(key, modifiers);
        bool actual = hotkey.IsSafeForAppOrResultHotkey(out string? reason);

        Assert.Equal(expectedSafe, actual);
        if (expectedSafe)
            Assert.Null(reason);
        else
            Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void UpdateHotkey_PersistsCustomizationAndResetsCleanly()
    {
        FakeSettingsAPI settings = new();
        using var manager = CreateManager(settings).Manager;

        Hotkey custom = new(Key.F2);
        Assert.True(manager.UpdateHotkey(DefaultHotkeys.TogglePreviewId, custom, out string? error));
        Assert.Null(error);
        Assert.Equal(custom, manager.GetHotkeyInformation(DefaultHotkeys.TogglePreviewId).Hotkey);
        Assert.Equal(custom.ToString(), settings.Hotkeys[DefaultHotkeys.TogglePreviewId]);
        Assert.Equal(1, settings.SaveCount);

        // Reload in a fresh HotkeyManager and verify persisted override is loaded
        using var reloaded = CreateManager(settings).Manager;
        Assert.Equal(custom, reloaded.GetHotkeyInformation(DefaultHotkeys.TogglePreviewId).Hotkey);

        // Disable hotkey and verify empty string persisted
        Assert.True(reloaded.UpdateHotkey(DefaultHotkeys.TogglePreviewId, default, out _));
        Assert.Equal(string.Empty, settings.Hotkeys[DefaultHotkeys.TogglePreviewId]);

        using var reloadedDisabled = CreateManager(settings).Manager;
        Assert.Equal(default, reloadedDisabled.GetHotkeyInformation(DefaultHotkeys.TogglePreviewId).Hotkey);

        // Reset back to default removes override entry
        Assert.True(reloadedDisabled.UpdateHotkey(DefaultHotkeys.TogglePreviewId, new Hotkey(Key.F1), out _));
        Assert.False(settings.Hotkeys.ContainsKey(DefaultHotkeys.TogglePreviewId));
    }

    [Fact]
    public void UpdateHotkey_RejectsDisablingNonDisablableHotkeys()
    {
        using var manager = CreateManager().Manager;

        Assert.False(manager.UpdateHotkey(DefaultHotkeys.TogglePowerLauncherId, default, out string? reason));
        Assert.NotNull(reason);
        Assert.True(manager.GetHotkeyInformation(DefaultHotkeys.TogglePowerLauncherId).Hotkey.IsValid);

        // Navigation extra hotkeys default to None and can be cleared without disabling built-in keys
        Hotkey ctrlM = new(Key.M, ModifierKeys.Control);
        Assert.True(manager.UpdateHotkey(DefaultHotkeys.OpenResultId, ctrlM, out _));
        Assert.True(manager.UpdateHotkey(DefaultHotkeys.OpenResultId, default, out _));
        Assert.Equal(default, manager.GetHotkeyInformation(DefaultHotkeys.OpenResultId).Hotkey);
        Assert.True(manager.TryResolveNavigation(new Hotkey(Key.Return), out NavigationAction action, out bool isFixed));
        Assert.Equal(NavigationAction.Confirm, action);
        Assert.True(isFixed);
    }

    [Fact]
    public void NavigationHotkeys_BuiltInAlwaysWorksAlongsideOptionalExtraHotkey()
    {
        FakeSettingsAPI settings = new();
        using var manager = CreateManager(settings).Manager;

        int nextCalls = 0;
        manager.BindCoreAppHotkey(DefaultHotkeys.SelectNextResultId, onTriggered: () => nextCalls++);
        static ActionContext CreateCtx() => new() { ResultPosition = default };

        // Built-in Down works by default and extra hotkey starts unset
        Assert.Equal(default, manager.GetHotkeyInformation(DefaultHotkeys.SelectNextResultId).Hotkey);
        Assert.True(manager.TryHandleKeyDown(new Hotkey(Key.Down), null, null, CreateCtx, () => { }));
        Assert.Equal(1, nextCalls);

        // Assign Ctrl+J as extra hotkey: both Down and Ctrl+J trigger the action
        Hotkey ctrlJ = new(Key.J, ModifierKeys.Control);
        Assert.True(manager.UpdateHotkey(DefaultHotkeys.SelectNextResultId, ctrlJ, out _));
        Assert.True(manager.TryHandleKeyDown(new Hotkey(Key.Down), null, null, CreateCtx, () => { }));
        Assert.True(manager.TryHandleKeyDown(ctrlJ, null, null, CreateCtx, () => { }));
        Assert.Equal(3, nextCalls);

        // TryResolveNavigation distinguishes built-in vs extra
        Assert.True(manager.TryResolveNavigation(new Hotkey(Key.Down), out NavigationAction fixedAction, out bool isFixed1));
        Assert.Equal(NavigationAction.SelectNext, fixedAction);
        Assert.True(isFixed1);

        Assert.True(manager.TryResolveNavigation(ctrlJ, out NavigationAction extraAction, out bool isFixed2));
        Assert.Equal(NavigationAction.SelectNext, extraAction);
        Assert.False(isFixed2);

        // Built-in primary keys cannot be stolen by another hotkey (including Shift+Right on Global)
        Assert.False(manager.IsHotkeyAvailable(DefaultHotkeys.TogglePreviewId, new Hotkey(Key.Down), out _));
        Assert.False(manager.IsHotkeyAvailable(DefaultHotkeys.MagicQueryId, new Hotkey(Key.Right, ModifierKeys.Shift), out _));
    }

    [Fact]
    public void LegacySavedPrimaryNavigationHotkey_IsIgnoredCleanlyWithoutConflict()
    {
        FakeSettingsAPI settings = new();
        settings.Hotkeys[DefaultHotkeys.SelectNextResultId] = "Down";
        settings.Hotkeys[DefaultHotkeys.SelectPreviousResultId] = "Control+K";

        using var manager = CreateManager(settings).Manager;

        Assert.Equal(default, manager.GetHotkeyInformation(DefaultHotkeys.SelectNextResultId).Hotkey);
        Assert.Equal(new Hotkey(Key.K, ModifierKeys.Control), manager.GetHotkeyInformation(DefaultHotkeys.SelectPreviousResultId).Hotkey);
    }

    [Fact]
    public void ConflictRules_AllowSharedResultHotkeysAcrossDifferentPlugins_ButBlockSamePluginAndCrossScope()
    {
        using var manager = CreateManager().Manager;

        PluginMetadata pluginA = CreatePluginMetadata("plugin-a", "Plugin A", new DummyPlugin());
        PluginMetadata pluginB = CreatePluginMetadata("plugin-b", "Plugin B", new DummyPlugin());

        Hotkey ctrlEnter = new(Key.Return, ModifierKeys.Control);

        ResultHotkeyInfo a1 = new()
        {
            Id = "a.open",
            Name = "Open Folder A",
            DefaultHotkey = ctrlEnter
        };
        ResultHotkeyInfo b1 = new()
        {
            Id = "b.open",
            Name = "Open Folder B",
            DefaultHotkey = ctrlEnter
        };
        ResultHotkeyInfo aDuplicate = new()
        {
            Id = "a.dup",
            Name = "Duplicate A",
            DefaultHotkey = ctrlEnter
        };

        Assert.Null(manager.RegisterHotkey(a1, pluginA));
        Assert.Null(manager.RegisterHotkey(b1, pluginB)); // Different plugin: allowed!
        HotkeyConflict? duplicateConflict = manager.RegisterHotkey(aDuplicate, pluginA); // Same plugin: conflict!
        Assert.NotNull(duplicateConflict);
        Assert.Equal(default, aDuplicate.Hotkey);

        // Self-availability returns true
        Assert.True(manager.IsHotkeyAvailable(a1.Id, ctrlEnter, out _));

        // App hotkey cannot steal a hotkey used by a plugin result hotkey
        Assert.False(manager.IsHotkeyAvailable(DefaultHotkeys.TogglePreviewId, ctrlEnter, out string? appConflictReason));
        Assert.Contains("Open Folder A", appConflictReason);

        // Global hotkey cannot steal a hotkey used by a plugin result hotkey
        Assert.False(manager.IsHotkeyAvailable(DefaultHotkeys.MagicQueryId, ctrlEnter, out _));

        // Global hotkey must have a modifier
        Assert.False(manager.IsHotkeyAvailable(DefaultHotkeys.MagicQueryId, new Hotkey(Key.F8), out _));
    }

    [Fact]
    public void TryHandleKeyDown_HybridResultHotkeys_PrioritizesPerResultOverSharedAndRespectsCanExecute()
    {
        using var manager = CreateManager().Manager;
        PluginMetadata plugin = CreatePluginMetadata("p1", "Plugin 1", new DummyPlugin());

        int sharedCalls = 0;
        int perResultCalls = 0;
        int hideCalls = 0;

        ResultHotkeyInfo hotkey = new()
        {
            Id = "p1.action",
            Name = "Plugin Action",
            DefaultHotkey = new(Key.Return, ModifierKeys.Control),
            CanExecute = r => r.ContextData is string s && s == "allowed",
            OnHotkeyTriggered = (_, _) =>
            {
                sharedCalls++;
                return true;
            }
        };

        Assert.Null(manager.RegisterHotkey(hotkey, plugin));

        static ActionContext CreateCtx() => new() { ResultPosition = new Point(10, 20) };

        // 1. Per-result handler overrides shared handler (even if CanExecute on shared would be false)
        Result perResultItem = new Result
        {
            Title = "Custom",
            ContextData = "disallowed"
        }.AddHotkeyAction(hotkey.Id, _ =>
        {
            perResultCalls++;
            return true;
        });

        Assert.True(manager.TryHandleKeyDown(hotkey.DefaultHotkey, perResultItem, plugin.ID, CreateCtx, () => hideCalls++));
        Assert.Equal(1, perResultCalls);
        Assert.Equal(0, sharedCalls);
        Assert.Equal(1, hideCalls);

        // 2. Shared handler fires when CanExecute returns true
        Result allowedItem = new() { Title = "Allowed", ContextData = "allowed" };
        Assert.True(manager.TryHandleKeyDown(hotkey.DefaultHotkey, allowedItem, plugin.ID, CreateCtx, () => hideCalls++));
        Assert.Equal(1, sharedCalls);
        Assert.Equal(2, hideCalls);

        // 3. Shared handler does NOT consume key when CanExecute returns false
        Result disallowedItem = new() { Title = "Disallowed", ContextData = "other" };
        Assert.False(manager.TryHandleKeyDown(hotkey.DefaultHotkey, disallowedItem, plugin.ID, CreateCtx, () => hideCalls++));
        Assert.Equal(1, sharedCalls);

        // 4. Does not fire for a different plugin
        Assert.False(manager.TryHandleKeyDown(hotkey.DefaultHotkey, allowedItem, "other-plugin", CreateCtx, () => hideCalls++));
    }

    [Fact]
    public void TryHandleKeyDown_AppHotkeyCanExecuteFalse_AllowsFallthrough()
    {
        using var manager = CreateManager().Manager;

        bool allow = false;
        int executed = 0;

        manager.BindCoreAppHotkey(
            DefaultHotkeys.ShowContextMenuId,
            onTriggered: () => executed++,
            canExecute: pressed => allow || pressed != new Hotkey(Key.Right));

        static ActionContext CreateCtx() => new() { ResultPosition = default };

        Assert.False(manager.TryHandleKeyDown(new Hotkey(Key.Right), null, null, CreateCtx, () => { }));
        Assert.Equal(0, executed);

        // Extra hotkey bypasses bare-Right caret guard
        Hotkey ctrlO = new(Key.O, ModifierKeys.Control);
        Assert.True(manager.UpdateHotkey(DefaultHotkeys.ShowContextMenuId, ctrlO, out _));
        Assert.True(manager.TryHandleKeyDown(ctrlO, null, null, CreateCtx, () => { }));
        Assert.Equal(1, executed);

        allow = true;
        Assert.True(manager.TryHandleKeyDown(new Hotkey(Key.Right), null, null, CreateCtx, () => { }));
        Assert.Equal(2, executed);
    }

    [Fact]
    public void SetPluginHotkeysEnabled_DeactivatesWithoutLosingConfiguredHotkeyAndDetectsReenableConflicts()
    {
        var (manager, _, globalService) = CreateManager();
        using var managerScope = manager;

        PluginMetadata plugin = CreatePluginMetadata("p1", "Plugin 1", new DummyPlugin());
        Hotkey combo = new(Key.K, ModifierKeys.Control | ModifierKeys.Alt);
        int triggerCount = 0;

        GlobalHotkeyInfo pluginGlobal = new()
        {
            Id = "p1.global",
            Name = "Plugin Global",
            DefaultHotkey = combo,
            OnHotkeyTriggered = () => triggerCount++
        };

        Assert.Null(manager.RegisterHotkey(pluginGlobal, plugin));
        Assert.Contains(combo, globalService.RegisteredHotkeys);

        globalService.SimulateTrigger(combo);
        Assert.Equal(1, triggerCount);

        // Disable plugin: removed from AdminHelper & won't trigger, but HotkeyInfo still shows configured combo
        Assert.Empty(manager.SetPluginHotkeysEnabled(plugin.ID, enabled: false));
        Assert.DoesNotContain(combo, globalService.RegisteredHotkeys);
        Assert.Equal(combo, pluginGlobal.Hotkey);

        globalService.SimulateTrigger(combo);
        Assert.Equal(1, triggerCount);

        // Another hotkey takes that combo while plugin is disabled
        Assert.True(manager.UpdateHotkey(DefaultHotkeys.MagicQueryId, combo, out _));

        // Re-enabling plugin detects conflict and disables the plugin hotkey
        IReadOnlyList<HotkeyConflict> conflicts = manager.SetPluginHotkeysEnabled(plugin.ID, enabled: true);
        Assert.Single(conflicts);
        Assert.Equal(default, pluginGlobal.Hotkey);
    }

    [Fact]
    public void GlobalHotkeyService_SyncsFullscreenRecordingAndPauseState()
    {
        FakeSettingsAPI settings = new() { IgnoreHotkeysOnFullscreen = true };
        var (manager, _, globalService) = CreateManager(settings);
        using var managerScope = manager;

        Assert.True(globalService.Initialized);
        Assert.True(globalService.IgnoreOnFullscreen);
        Assert.Contains(new Hotkey(modifiers: ModifierKeys.Windows), globalService.RegisteredHotkeys);

        settings.IgnoreHotkeysOnFullscreen = false;
        Assert.False(globalService.IgnoreOnFullscreen);

        Hotkey recorded = default;
        manager.OnGlobalHotkeyRecorded += h => recorded = h;

        manager.StartGlobalHotkeyRecording();
        Assert.True(globalService.RecordingMode);
        globalService.SimulateRecord(new Hotkey(Key.Space, ModifierKeys.Alt));
        Assert.Equal(new Hotkey(Key.Space, ModifierKeys.Alt), recorded);

        manager.StopGlobalHotkeyRecording();
        Assert.False(globalService.RecordingMode);

        manager.SetGlobalHotkeysPaused(true);
        Assert.True(globalService.Paused);
        manager.SetGlobalHotkeysPaused(false);
        Assert.False(globalService.Paused);
    }

    [Fact]
    public async Task PluginManager_InitializePluginsAsync_RegistersHotkeysForInitializedPluginsOnly()
    {
        var (hotkeyManager, _, _) = CreateManager();
        using var managerScope = hotkeyManager;

        HotkeyProviderTestPlugin goodPlugin = new("good.hk", new Hotkey(Key.F9));
        HotkeyProviderTestPlugin failedPlugin = new("bad.hk", new Hotkey(Key.F10)) { ThrowOnInit = true };

        PluginMetadata goodMeta = CreatePluginMetadata("good", "Good", goodPlugin);
        PluginMetadata failedMeta = CreatePluginMetadata("bad", "Bad", failedPlugin);

        await using PluginManager pluginManager = new(NullLoggerFactory.Instance, [goodMeta, failedMeta], hotkeyManager);
        pluginManager.LoadPlugins(new PluginsSettings());
        await pluginManager.InitializePluginsAsync();

        Assert.Single(hotkeyManager.GetPluginHotkeys("good"));
        Assert.Equal(new Hotkey(Key.F9), hotkeyManager.GetHotkeyInformation("good.hk").Hotkey);
        Assert.Empty(hotkeyManager.GetPluginHotkeys("bad"));
    }

    [Fact]
    public void DynamicHotkeyRegistration_UnregisterWithRemoveSavedBinding_CleansUpSettingsAndGlobalService()
    {
        FakeSettingsAPI settings = new();
        var (manager, _, globalService) = CreateManager(settings);
        using var managerScope = manager;

        PluginMetadata plugin = CreatePluginMetadata("p1", "Plugin 1", new DummyPlugin());
        Hotkey combo = new(Key.Q, ModifierKeys.Control | ModifierKeys.Alt);
        int triggerCount = 0;
        int changedCount = 0;
        manager.HotkeysChanged += () => changedCount++;

        GlobalHotkeyInfo dynamicHotkey = new()
        {
            Id = "p1.dynamic.1",
            Name = "Custom Query",
            DefaultHotkey = default,
            OnHotkeyTriggered = () => triggerCount++
        };

        Assert.Null(manager.RegisterHotkey(dynamicHotkey, plugin));
        Assert.Equal(1, changedCount);
        Assert.Equal(default, dynamicHotkey.Hotkey);
        Assert.DoesNotContain(combo, globalService.RegisteredHotkeys);

        Assert.True(manager.UpdateHotkey(dynamicHotkey.Id, combo, out _));
        Assert.Equal(combo, dynamicHotkey.Hotkey);
        Assert.Equal(combo.ToString(), settings.Hotkeys[dynamicHotkey.Id]);
        Assert.Contains(combo, globalService.RegisteredHotkeys);

        globalService.SimulateTrigger(combo);
        Assert.Equal(1, triggerCount);

        // Unregister without removing saved binding preserves Settings.Hotkeys entry
        manager.UnregisterHotkey(dynamicHotkey.Id, removeSavedBinding: false);
        Assert.Equal(2, changedCount);
        Assert.Empty(manager.GetPluginHotkeys(plugin.ID));
        Assert.DoesNotContain(combo, globalService.RegisteredHotkeys);
        Assert.True(settings.Hotkeys.ContainsKey(dynamicHotkey.Id));

        // Re-registering restores saved binding automatically
        GlobalHotkeyInfo reregistered = new()
        {
            Id = "p1.dynamic.1",
            Name = "Custom Query",
            DefaultHotkey = default,
            OnHotkeyTriggered = () => triggerCount++
        };
        Assert.Null(manager.RegisterHotkey(reregistered, plugin));
        Assert.Equal(combo, reregistered.Hotkey);
        Assert.Contains(combo, globalService.RegisteredHotkeys);

        // Unregister with removeSavedBinding: true cleans up Settings.Hotkeys and saves
        int saveCountBefore = settings.SaveCount;
        manager.UnregisterHotkey(reregistered.Id, removeSavedBinding: true);
        Assert.False(settings.Hotkeys.ContainsKey(reregistered.Id));
        Assert.Equal(saveCountBefore + 1, settings.SaveCount);
        Assert.DoesNotContain(combo, globalService.RegisteredHotkeys);
    }

    [Fact]
    public void UnregisterPluginHotkeys_RemovesOnlyPluginHotkeysAndPreservesSavedBindings()
    {
        FakeSettingsAPI settings = new();
        var (manager, _, globalService) = CreateManager(settings);
        using var scope = manager;

        PluginMetadata pluginA = CreatePluginMetadata("pA", "Plugin A", new DummyPlugin());
        PluginMetadata pluginB = CreatePluginMetadata("pB", "Plugin B", new DummyPlugin());

        Hotkey customA = new(Key.K, ModifierKeys.Control | ModifierKeys.Alt);
        Hotkey defaultB = new(Key.L, ModifierKeys.Control | ModifierKeys.Alt);

        GlobalHotkeyInfo hkA = new() { Id = "pA.hk", Name = "A Hotkey", DefaultHotkey = default };
        GlobalHotkeyInfo hkB = new() { Id = "pB.hk", Name = "B Hotkey", DefaultHotkey = defaultB };

        Assert.Empty(manager.RegisterPluginHotkeys(pluginA, [hkA]));
        Assert.Empty(manager.RegisterPluginHotkeys(pluginB, [hkB]));
        Assert.True(manager.UpdateHotkey(hkA.Id, customA, out _));
        Assert.Contains(customA, globalService.RegisteredHotkeys);

        manager.UnregisterPluginHotkeys(pluginA.ID);
        Assert.Empty(manager.GetPluginHotkeys(pluginA.ID));
        Assert.Single(manager.GetPluginHotkeys(pluginB.ID));
        Assert.DoesNotContain(customA, globalService.RegisteredHotkeys);
        Assert.Contains(defaultB, globalService.RegisteredHotkeys);
        Assert.True(settings.Hotkeys.ContainsKey(hkA.Id));

        // Re-registering restores the user's saved binding
        GlobalHotkeyInfo hkAReregistered = new() { Id = "pA.hk", Name = "A Hotkey", DefaultHotkey = default };
        Assert.Empty(manager.RegisterPluginHotkeys(pluginA, [hkAReregistered]));
        Assert.Equal(customA, hkAReregistered.Hotkey);
        Assert.Contains(customA, globalService.RegisteredHotkeys);
    }

    private sealed class DummyPlugin : IPlugin
    {
        public ValueTask InitAsync(PluginInitContext context) => ValueTask.CompletedTask;
    }

    private sealed class HotkeyProviderTestPlugin(string hotkeyId, Hotkey defaultHotkey) : IPlugin, IHotkeysProvider
    {
        public bool ThrowOnInit { get; init; }

        public ValueTask InitAsync(PluginInitContext context)
        {
            if (ThrowOnInit)
                throw new InvalidOperationException("Init failure");

            return ValueTask.CompletedTask;
        }

        public IEnumerable<HotkeyInfo> RegisterHotkeys()
        {
            yield return new ResultHotkeyInfo
            {
                Id = hotkeyId,
                Name = "Test Result Hotkey",
                DefaultHotkey = defaultHotkey
            };
        }
    }

    [Fact]
    public void TouchpadGestureHotkey_ParseSerializeFormatAndValidate()
    {
        foreach (TouchpadGesture gesture in Enum.GetValues<TouchpadGesture>())
        {
            if (gesture == TouchpadGesture.None)
                continue;

            Hotkey hotkey = new(gesture);
            Assert.True(hotkey.IsValid);
            Assert.True(hotkey.IsTouchpadGesture);
            Assert.True(hotkey.IsValidGlobalHotkey);

            string serialized = hotkey.ToString();
            Assert.Equal($"Touchpad:{gesture}", serialized);
            Assert.True(Hotkey.TryParse(serialized, out Hotkey parsed));
            Assert.Equal(hotkey, parsed);
            Assert.True(Hotkey.TryParse(serialized.ToLowerInvariant(), out Hotkey parsedLower));
            Assert.Equal(hotkey, parsedLower);

            string[] parts = hotkey.ToDisplayParts();
            Assert.Single(parts);
            Assert.False(string.IsNullOrWhiteSpace(parts[0]));
            Assert.Equal(parts[0], hotkey.ToDisplayString());

            // Not allowed as App or Result hotkey
            Assert.False(hotkey.IsSafeForAppOrResultHotkey(out string? reason));
            Assert.False(string.IsNullOrWhiteSpace(reason));
        }

        // Invalid touchpad gesture representations are rejected
        Assert.False(Hotkey.TryParse("Touchpad:", out _));
        Assert.False(Hotkey.TryParse("Touchpad:None", out _));
        Assert.False(Hotkey.TryParse("Touchpad:1", out _));
        Assert.False(Hotkey.TryParse("Touchpad:FiveFingerSwipeLeft", out _));

        // Mixed gesture + key/modifiers is invalid
        Hotkey mixed = new() { Gesture = TouchpadGesture.ThreeFingerTap, MainKey = Key.A };
        Assert.False(mixed.IsValid);
        Assert.False(mixed.IsTouchpadGesture);
        Assert.False(mixed.IsValidGlobalHotkey);
    }

    [Fact]
    public void TouchpadGestureHotkey_AssignPersistSyncTriggerAndConflictCheck()
    {
        FakeSettingsAPI settings = new();
        var (manager, _, globalService) = CreateManager(settings);
        using var scope = manager;

        Hotkey swipeLeft = new(TouchpadGesture.ThreeFingerSwipeLeft);
        Hotkey fourFingerUp = new(TouchpadGesture.FourFingerSwipeUp);

        int triggerCount = 0;
        GlobalHotkeyInfo clipboardPopup = new()
        {
            Id = "test.clipboard.popup",
            Name = "Open Clipboard Popup",
            DefaultHotkey = new(Key.V, ModifierKeys.Control | ModifierKeys.Shift),
            OnHotkeyTriggered = () => triggerCount++
        };
        Assert.Null(manager.RegisterHotkey(clipboardPopup));

        // Replacing keyboard hotkey with touchpad gesture
        Assert.True(manager.UpdateHotkey(clipboardPopup.Id, swipeLeft, out string? error));
        Assert.Null(error);
        Assert.Equal(swipeLeft, clipboardPopup.Hotkey);
        Assert.Equal("Touchpad:ThreeFingerSwipeLeft", settings.Hotkeys[clipboardPopup.Id]);
        Assert.Contains(swipeLeft, globalService.RegisteredHotkeys);
        Assert.DoesNotContain(clipboardPopup.DefaultHotkey, globalService.RegisteredHotkeys);

        // Triggers action when AdminHelper reports the gesture
        globalService.SimulateTrigger(swipeLeft);
        Assert.Equal(1, triggerCount);

        // Conflict with another global hotkey
        Assert.False(manager.IsHotkeyAvailable(DefaultHotkeys.MagicQueryId, swipeLeft, out string? conflictReason));
        Assert.Contains("Open Clipboard Popup", conflictReason);

        // Rejected for app hotkey
        Assert.False(manager.IsHotkeyAvailable(DefaultHotkeys.TogglePreviewId, fourFingerUp, out string? appReason));
        Assert.NotNull(appReason);

        // Reload from persisted settings restores the gesture hotkey cleanly
        var (reloaded, _, reloadedGlobalService) = CreateManager(settings);
        using var reloadedScope = reloaded;

        GlobalHotkeyInfo reloadedPopup = new()
        {
            Id = "test.clipboard.popup",
            Name = "Open Clipboard Popup",
            DefaultHotkey = new(Key.V, ModifierKeys.Control | ModifierKeys.Shift)
        };
        Assert.Null(reloaded.RegisterHotkey(reloadedPopup));
        Assert.Equal(swipeLeft, reloadedPopup.Hotkey);
        Assert.Contains(swipeLeft, reloadedGlobalService.RegisteredHotkeys);
    }

    [Fact]
    public void AdminHelperProtocol_RoundTripsTouchpadGestureMessages()
    {
        AdminHelperMessage triggerMsg = new()
        {
            Type = AdminHelperMessageType.HotkeyTriggered,
            Gesture = (int)TouchpadGesture.FourFingerSwipeUp
        };
        AdminHelperMessage? deserializedTrigger = AdminHelperProtocol.Deserialize(AdminHelperProtocol.Serialize(triggerMsg));
        Assert.NotNull(deserializedTrigger);
        Assert.Equal(AdminHelperMessageType.HotkeyTriggered, deserializedTrigger.Type);
        Assert.Equal((int)TouchpadGesture.FourFingerSwipeUp, deserializedTrigger.Gesture);

        AdminHelperMessage setMsg = new()
        {
            Type = AdminHelperMessageType.SetRegisteredHotkeys,
            Hotkeys =
            [
                new AdminHelperHotkey((int)Key.Space, (int)ModifierKeys.Alt),
                new AdminHelperHotkey(0, 0, (int)TouchpadGesture.ThreeFingerSwipeLeft)
            ]
        };
        AdminHelperMessage? deserializedSet = AdminHelperProtocol.Deserialize(AdminHelperProtocol.Serialize(setMsg));
        Assert.NotNull(deserializedSet?.Hotkeys);
        Assert.Equal(2, deserializedSet.Hotkeys.Length);
        Assert.Equal(0, deserializedSet.Hotkeys[0].Gesture);
        Assert.Equal((int)TouchpadGesture.ThreeFingerSwipeLeft, deserializedSet.Hotkeys[1].Gesture);
    }

    [Fact]
    public void NullSavedHotkeyValue_DoesNotThrowAndDisablesHotkey()
    {
        FakeSettingsAPI settings = new();
        settings.Hotkeys["p.null"] = null!;
        var (manager, _, _) = CreateManager(settings);
        using var scope = manager;

        Hotkey defaultBinding = new(Key.N, ModifierKeys.Control | ModifierKeys.Alt);
        GlobalHotkeyInfo info = new()
        {
            Id = "p.null",
            Name = "Null Value Hotkey",
            DefaultHotkey = defaultBinding
        };

        HotkeyConflict? conflict = manager.RegisterHotkey(info);
        Assert.Null(conflict);
        Assert.Equal(default, info.Hotkey);
    }

    private sealed class FakeGlobalHotkeyService : IGlobalHotkeyService
    {
        public event Action<Hotkey>? OnHotkeyTriggered;
        public event Action<Hotkey>? OnHotkeyRecorded;

        public bool Initialized { get; private set; }
        public bool RecordingMode { get; private set; }
        public bool Paused { get; private set; }
        public bool IgnoreOnFullscreen { get; private set; }
        public HashSet<Hotkey> RegisteredHotkeys { get; private set; } = [];

        public void Initialize() => Initialized = true;
        public void SetRegisteredHotkeys(IReadOnlyCollection<Hotkey> hotkeys) => RegisteredHotkeys = [.. hotkeys];
        public void SetRecordingMode(bool recording) => RecordingMode = recording;
        public void SetPaused(bool paused) => Paused = paused;
        public void SetIgnoreHotkeysOnFullscreen(bool ignore) => IgnoreOnFullscreen = ignore;

        public void SimulateTrigger(Hotkey hotkey) => OnHotkeyTriggered?.Invoke(hotkey);
        public void SimulateRecord(Hotkey hotkey) => OnHotkeyRecorded?.Invoke(hotkey);

        public void Dispose() { }
    }
}

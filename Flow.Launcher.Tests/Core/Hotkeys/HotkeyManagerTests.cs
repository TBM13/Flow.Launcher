using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Core.Settings;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flow.Launcher.Tests.Core.Hotkeys;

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
        ActionKeywords = ["*"],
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
    [InlineData(Key.None, ModifierKeys.Control, false)]
    [InlineData(Key.F1, ModifierKeys.None, true)]
    [InlineData(Key.Tab, ModifierKeys.None, true)]
    [InlineData(Key.Return, ModifierKeys.None, true)]
    [InlineData(Key.Right, ModifierKeys.Shift, true)]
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

        Assert.False(manager.UpdateHotkey(DefaultHotkeys.ToggleFlowLauncherId, default, out string? reason));
        Assert.NotNull(reason);
        Assert.True(manager.GetHotkeyInformation(DefaultHotkeys.ToggleFlowLauncherId).Hotkey.IsValid);

        Assert.False(manager.UpdateHotkey(DefaultHotkeys.OpenResultId, default, out _));
        Assert.False(manager.UpdateHotkey(DefaultHotkeys.EscapeId, default, out _));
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

        Assert.True(manager.TryHandleKeyDown(hotkey.DefaultHotkey, perResultItem, plugin.ID, false, CreateCtx, () => hideCalls++));
        Assert.Equal(1, perResultCalls);
        Assert.Equal(0, sharedCalls);
        Assert.Equal(1, hideCalls);

        // 2. Shared handler fires when CanExecute returns true
        Result allowedItem = new() { Title = "Allowed", ContextData = "allowed" };
        Assert.True(manager.TryHandleKeyDown(hotkey.DefaultHotkey, allowedItem, plugin.ID, false, CreateCtx, () => hideCalls++));
        Assert.Equal(1, sharedCalls);
        Assert.Equal(2, hideCalls);

        // 3. Shared handler does NOT consume key when CanExecute returns false
        Result disallowedItem = new() { Title = "Disallowed", ContextData = "other" };
        Assert.False(manager.TryHandleKeyDown(hotkey.DefaultHotkey, disallowedItem, plugin.ID, false, CreateCtx, () => hideCalls++));
        Assert.Equal(1, sharedCalls);

        // 4. Does not fire for a different plugin or in context menu mode
        Assert.False(manager.TryHandleKeyDown(hotkey.DefaultHotkey, allowedItem, "other-plugin", false, CreateCtx, () => hideCalls++));
        Assert.False(manager.TryHandleKeyDown(hotkey.DefaultHotkey, allowedItem, plugin.ID, isContextMenuSelected: true, CreateCtx, () => hideCalls++));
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
            canExecute: () => allow);

        static ActionContext CreateCtx() => new() { ResultPosition = default };

        Assert.False(manager.TryHandleKeyDown(new Hotkey(Key.Right), null, null, false, CreateCtx, () => { }));
        Assert.Equal(0, executed);

        allow = true;
        Assert.True(manager.TryHandleKeyDown(new Hotkey(Key.Right), null, null, false, CreateCtx, () => { }));
        Assert.Equal(1, executed);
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
    public void PluginViewModel_RefreshesHotkeysOnHotkeysChanged_AndUnsubscribesOnDispose()
    {
        var (manager, _, _) = CreateManager();
        using var managerScope = manager;

        PluginMetadata plugin = CreatePluginMetadata("p1", "Plugin 1", new DummyPlugin());
        PluginMetadata otherPlugin = CreatePluginMetadata("p2", "Plugin 2", new DummyPlugin());

        using Flow.Launcher.ViewModel.PluginViewModel vm = new(
            new(NullLoggerFactory.Instance),
            new FakeImageLoader(),
            manager,
            plugin,
            new Flow.Launcher.Core.UserSettings.Plugin
            {
                ID = plugin.ID,
                Name = plugin.Name,
                Version = plugin.Version,
                ActionKeywords = [],
                Priority = 0
            });

        Assert.False(vm.HasHotkeys);
        Assert.Empty(vm.Hotkeys);

        GlobalHotkeyInfo hk1 = new() { Id = "p1.h1", Name = "First", DefaultHotkey = default };
        GlobalHotkeyInfo otherHk = new() { Id = "p2.h1", Name = "Other", DefaultHotkey = default };

        manager.RegisterHotkey(hk1, plugin);
        Assert.True(vm.HasHotkeys);
        Assert.Single(vm.Hotkeys);
        Assert.Same(hk1, vm.Hotkeys[0]);

        // Unrelated plugin hotkey does not affect this VM
        manager.RegisterHotkey(otherHk, otherPlugin);
        Assert.Single(vm.Hotkeys);

        // Unregister removes from VM
        manager.UnregisterHotkey(hk1.Id, removeSavedBinding: true);
        Assert.False(vm.HasHotkeys);
        Assert.Empty(vm.Hotkeys);

        // After dispose, VM stops reacting to HotkeysChanged
        vm.Dispose();
        GlobalHotkeyInfo hk2 = new() { Id = "p1.h2", Name = "Second", DefaultHotkey = default };
        manager.RegisterHotkey(hk2, plugin);
        Assert.Empty(vm.Hotkeys);
    }

    private sealed class FakeImageLoader : IImageLoader
    {
        public System.Windows.Media.ImageSource GenericImageIcon { get; } = new System.Windows.Media.DrawingImage();
        public System.Windows.Media.ImageSource GenericProgramIcon { get; } = new System.Windows.Media.DrawingImage();
        public System.Windows.Media.ImageSource LoadingIcon { get; } = new System.Windows.Media.DrawingImage();
        public ValueTask<System.Windows.Media.ImageSource> LoadAsync(string path, bool loadFullImage = false) =>
            ValueTask.FromResult(GenericProgramIcon);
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

    private sealed class FakeSettingsAPI : ISettingsAPI
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public event PropertyChangingEventHandler? PropertyChanging { add { } remove { } }

        public int SaveCount { get; private set; }
        public void Save() => SaveCount++;

        public bool StartOnSystemStartup { get; set; }
        public bool ShowTaskbarWhenOpened { get; set; }
        public DisplayType Display { get; set; }
        public int DisplayNumber { get; set; }
        public double LastDisplayWidth { get; set; }
        public double LastDisplayHeight { get; set; }
        public DisplayPosition DisplayPosition { get; set; }
        public double CustomDisplayPositionLeft { get; set; }
        public double CustomDisplayPositionTop { get; set; }
        public bool HideOnLostFocus { get; set; }
        public bool ShowHomePage { get; set; }
        public bool AlwaysPreview { get; set; }
        public SearchPrecision QuerySearchPrecision { get; set; } = SearchPrecision.Regular;
        public LastQueryMode LastQueryMode { get; set; }
        public ColorScheme ColorScheme { get; set; }
        public int MaxResultsToShow { get; set; }
        public double WindowWidth { get; set; }
        public double SettingWindowWidth { get; set; }
        public double SettingWindowHeight { get; set; }
        public bool SettingWindowMaximized { get; set; }

        private bool _ignoreHotkeysOnFullscreen;
        public bool IgnoreHotkeysOnFullscreen
        {
            get => _ignoreHotkeysOnFullscreen;
            set
            {
                if (_ignoreHotkeysOnFullscreen == value)
                    return;
                _ignoreHotkeysOnFullscreen = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IgnoreHotkeysOnFullscreen)));
            }
        }

        public Dictionary<string, string> Hotkeys { get; } = [];
        public PluginsSettings PluginSettings { get; } = new();
    }
}

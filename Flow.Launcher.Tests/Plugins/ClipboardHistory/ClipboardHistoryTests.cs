using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Flow.Launcher.AdminHelper.IPC;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Core.Text;
using Flow.Launcher.Plugin.ClipboardHistory;
using Flow.Launcher.Plugin.ClipboardHistory.Core;
using Flow.Launcher.Plugin.ClipboardHistory.UI;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.Tests.TestUtilities;
using Microsoft.Extensions.Logging.Abstractions;
using ClipboardSettings = Flow.Launcher.Plugin.ClipboardHistory.Settings;

namespace Flow.Launcher.Tests.Plugins.ClipboardHistory;

public class ClipboardHistoryTests
{
    private sealed class FakeClipboardPlatformService : IClipboardPlatformService
    {
        public uint SequenceNumber { get; set; } = 1;
        public uint LastWrittenSequenceNumber { get; set; }
        public ClipboardEntry? NextReadEntry { get; set; }
        public bool WriteShouldSucceed { get; set; } = true;
        public List<ClipboardEntry> WrittenEntries { get; } = [];
        public List<(nint TargetHwnd, bool WaitForMainWindowHide)> PasteCalls { get; } = [];

        public uint GetClipboardSequenceNumber() => SequenceNumber;

        public Task<ClipboardEntry?> ReadCurrentClipboardAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(NextReadEntry);

        public Task<bool> WriteEntryAsync(ClipboardEntry entry, CancellationToken cancellationToken = default)
        {
            if (!WriteShouldSucceed)
                return Task.FromResult(false);

            WrittenEntries.Add(entry);
            SequenceNumber++;
            LastWrittenSequenceNumber = SequenceNumber;
            return Task.FromResult(true);
        }

        public nint GetForegroundWindow() => new(0x1234);

        public Task PasteToWindowAsync(
            nint targetForegroundHwnd,
            bool waitForMainWindowHide = false,
            Func<bool>? isMainWindowVisible = null)
        {
            PasteCalls.Add((targetForegroundHwnd, waitForMainWindowHide));
            return Task.CompletedTask;
        }
    }

    private static byte[] CreateValidPngBytes(int width = 4, int height = 4)
    {
        byte[] result = [];
        StaThreadHelper.Run(() =>
        {
            WriteableBitmap wb = new(width, height, 96, 96, PixelFormats.Bgra32, null);
            byte[] pixels = new byte[width * height * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;     // B
                pixels[i + 1] = 128; // G
                pixels[i + 2] = 64;  // R
                pixels[i + 3] = 255; // A
            }
            wb.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
            wb.Freeze();

            PngBitmapEncoder encoder = new();
            encoder.Frames.Add(BitmapFrame.Create(wb));
            using MemoryStream ms = new();
            encoder.Save(ms);
            result = ms.ToArray();
        });

        return result;
    }

    [Fact]
    public void Metadata_HasExpectedKeywordAndGlobalQueryDisabled()
    {
        var metadata = PluginMetadataDefinition.Metadata;
        Assert.Equal("Clipboard History", metadata.Name);
        Assert.Equal(["cb"], metadata.ActionKeywords);
        Assert.False(metadata.GlobalQueryEnabled);
    }

    [Fact]
    public void RegisterHotkeys_PopupGlobalHotkeyIsUnsetByDefault()
    {
        Main plugin = new(new FakeClipboardPlatformService(), enableClipboardMonitor: false);
        List<HotkeyInfo> hotkeys = [.. plugin.RegisterHotkeys()];

        GlobalHotkeyInfo popupHotkey = Assert.Single(hotkeys.OfType<GlobalHotkeyInfo>());
        Assert.Equal(Main.OpenPopupHotkeyId, popupHotkey.Id);
        Assert.Equal(default, popupHotkey.DefaultHotkey);

        Assert.Contains(hotkeys.OfType<ResultHotkeyInfo>(), h => h.Id == Main.PinEntryHotkeyId);
        Assert.Contains(hotkeys.OfType<ResultHotkeyInfo>(), h => h.Id == Main.DeleteEntryHotkeyId);
    }

    [Fact]
    public void Store_OrdersLatestToOldest_AndDeduplicatesByPromotingExisting()
    {
        ClipboardHistoryStore store = new(maxItems: 10);
        DateTimeOffset t0 = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

        ClipboardEntry first = store.AddOrPromote(ClipboardEntry.CreateText("alpha", t0));
        ClipboardEntry second = store.AddOrPromote(ClipboardEntry.CreateText("beta", t0.AddSeconds(5)));
        ClipboardEntry third = store.AddOrPromote(ClipboardEntry.CreateText("gamma", t0.AddSeconds(10)));

        IReadOnlyList<ClipboardEntry> snapshot = store.GetSnapshot();
        Assert.Equal([third.Id, second.Id, first.Id], snapshot.Select(e => e.Id));

        // Re-copying "alpha" promotes the same entry to top without creating a duplicate
        ClipboardEntry promoted = store.AddOrPromote(ClipboardEntry.CreateText("alpha", t0.AddSeconds(20)));
        Assert.Equal(first.Id, promoted.Id);
        Assert.Equal(3, store.Count);
        Assert.Equal([first.Id, third.Id, second.Id], store.GetSnapshot().Select(e => e.Id));
    }

    [Fact]
    public void Store_PinningKeepsEntriesAtTopAndProtectsFromEviction()
    {
        ClipboardHistoryStore store = new(maxItems: 10);
        DateTimeOffset t0 = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

        ClipboardEntry pinned = store.AddOrPromote(ClipboardEntry.CreateText("important", t0));
        Assert.True(store.TogglePin(pinned.Id));
        Assert.True(pinned.IsPinned);

        for (int i = 0; i < 15; i++)
            store.AddOrPromote(ClipboardEntry.CreateText($"item-{i}", t0.AddSeconds(i + 1)));

        IReadOnlyList<ClipboardEntry> snapshot = store.GetSnapshot();
        Assert.Equal(11, snapshot.Count); // 1 pinned + 10 unpinned
        Assert.Equal(pinned.Id, snapshot[0].Id);
        Assert.Equal("item-14", snapshot[1].Text);
        Assert.Equal("item-5", snapshot[^1].Text);
    }

    [Fact]
    public void Store_ClearAllRemovesPinnedAndUnpinned()
    {
        ClipboardHistoryStore store = new();
        ClipboardEntry a = store.AddOrPromote(ClipboardEntry.CreateText("one"));
        store.TogglePin(a.Id);
        store.AddOrPromote(ClipboardEntry.CreateText("two"));

        Assert.Equal(1, store.Clear(includePinned: false));
        Assert.Equal(1, store.Count);
        Assert.Equal(a.Id, store.GetSnapshot()[0].Id);

        Assert.Equal(1, store.Clear(includePinned: true));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void ClipboardEntry_SupportsTextImageAndFiles()
    {
        // Text preview normalization
        ClipboardEntry textEntry = ClipboardEntry.CreateText("  line 1\r\n  line 2\nline 3\nline 4  ");
        Assert.Equal(ClipboardEntryKind.Text, textEntry.Kind);
        Assert.Equal(4, textEntry.LineCount);
        Assert.Equal("line 1 line 2 line 3 line 4", textEntry.SingleLinePreview);
        Assert.Contains("…", textEntry.MultiLinePreview);

        // Files normalization & deduplication
        ClipboardEntry filesEntry = ClipboardEntry.CreateFiles([@"C:\Temp\report.pdf", @"C:\Temp\REPORT.PDF", @"C:\Temp\notes.txt"]);
        Assert.Equal(ClipboardEntryKind.Files, filesEntry.Kind);
        Assert.Equal(2, filesEntry.FilePaths.Count);
        Assert.Equal("report.pdf (+1 more)", filesEntry.SingleLinePreview);

        // Image PNG round-trip
        byte[] pngBytes = CreateValidPngBytes(12, 8);
        ClipboardEntry imageEntry = ClipboardEntry.CreateImage(pngBytes, 12, 8, thumbnail: null);
        Assert.Equal(ClipboardEntryKind.Image, imageEntry.Kind);
        Assert.Equal("Image (12 × 8)", imageEntry.SingleLinePreview);

        StaThreadHelper.Run(() =>
        {
            BitmapSource? decoded = imageEntry.DecodeFullImage();
            Assert.NotNull(decoded);
            Assert.True(decoded.IsFrozen);
            Assert.Equal(12, decoded.PixelWidth);
            Assert.Equal(8, decoded.PixelHeight);
        });
    }

    [Fact]
    public void PopupPositionCalculator_ClampsInsideMonitorWorkArea()
    {
        Rect primary = new(0, 0, 1920, 1040);

        // Near top-left center: stays at cursor
        (int x1, int y1) = PopupPositionCalculator.CalculatePhysicalPosition(400, 300, 380, 470, primary);
        Assert.Equal((400, 300), (x1, y1));

        // Near bottom-right corner: clamped inside work area with 8px margin
        (int x2, int y2) = PopupPositionCalculator.CalculatePhysicalPosition(1880, 1000, 380, 470, primary);
        Assert.Equal(1920 - 380 - 8, x2);
        Assert.Equal(1040 - 470 - 8, y2);

        // Secondary monitor with negative coordinates
        Rect leftMonitor = new(-1920, 0, 1920, 1080);
        (int x3, int y3) = PopupPositionCalculator.CalculatePhysicalPosition(-1918, -10, 380, 470, leftMonitor);
        Assert.Equal(-1920 + 8, x3);
        Assert.Equal(8, y3);
    }

    [Fact]
    public void PopupViewModel_NavigationWrapsSearchFiltersAndActionsWork()
    {
        ClipboardHistoryStore store = new();
        DateTimeOffset t0 = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        store.AddOrPromote(ClipboardEntry.CreateText("oldest item", t0));
        store.AddOrPromote(ClipboardEntry.CreateText("middle item", t0.AddSeconds(5)));
        store.AddOrPromote(ClipboardEntry.CreateText("newest item", t0.AddSeconds(10)));

        List<(ClipboardEntry Entry, bool CopyOnly, nint Hwnd)> activated = [];
        ClipboardPopupViewModel vm = new(
            store,
            () => new StringMatcher(),
            (entry, copyOnly, hwnd) => activated.Add((entry, copyOnly, hwnd)));

        vm.ResetAndRefresh(new nint(0x999));
        Assert.Equal(3, vm.Items.Count);
        Assert.Equal("newest item", vm.Items[0].Entry.Text);
        Assert.Equal(0, vm.SelectedIndex);

        // Wrap around up -> last
        vm.SelectPrevious();
        Assert.Equal(2, vm.SelectedIndex);
        Assert.Equal("oldest item", vm.SelectedItem?.Entry.Text);

        // Wrap around down -> first
        vm.SelectNext();
        Assert.Equal(0, vm.SelectedIndex);

        // First / Last
        vm.SelectLast();
        Assert.Equal(2, vm.SelectedIndex);
        vm.SelectFirst();
        Assert.Equal(0, vm.SelectedIndex);

        // Search filters instantaneously
        vm.SearchText = "middle";
        Assert.Single(vm.Items);
        Assert.Equal("middle item", vm.SelectedItem?.Entry.Text);

        // Copy-only activation
        Assert.True(vm.ActivateSelected(copyOnly: true));
        Assert.Single(activated);
        Assert.True(activated[0].CopyOnly);
        Assert.Equal(new nint(0x999), activated[0].Hwnd);

        // Clear search & delete item
        vm.SearchText = string.Empty;
        Assert.Equal(3, vm.Items.Count);
        vm.TogglePin(vm.Items[0]); // pin newest item
        Assert.True(vm.HasClearableHistory);

        vm.DeleteItem(vm.Items[1]);
        Assert.Equal(2, vm.Items.Count);
        Assert.Equal(1, vm.SelectedIndex);

        // ClearAll keeps pinned items and disables HasClearableHistory
        vm.ClearAll();
        Assert.Single(vm.Items);
        Assert.True(vm.Items[0].IsPinned);
        Assert.True(vm.HasItems);
        Assert.True(vm.HasAnyHistory);
        Assert.False(vm.HasClearableHistory);

        vm.ClearDisplayedItems();
        Assert.Empty(vm.Items);
        Assert.False(vm.HasItems);

        vm.Detach();
    }

    [Fact]
    public async Task PopupItemViewModel_LoadFileIconAsync_LoadsOnceAndKeepsFallbackOnAppIcon()
    {
        ImageSource expectedIcon = FakeImageLoader.CreateFrozenImage();
        FakeImageLoader loader = new()
        {
            LoadHandler = (path, _) => ValueTask.FromResult(
                path.EndsWith(".missing", StringComparison.Ordinal) ? Icons.App : expectedIcon)
        };

        ClipboardEntry filesEntry = ClipboardEntry.CreateFiles([@"C:\Temp\report.pdf", @"C:\Temp\notes.txt"]);
        ClipboardPopupItemViewModel fileItem = new(filesEntry, DateTimeOffset.Now, loader);

        Assert.Null(fileItem.FileIcon);
        Assert.False(fileItem.HasFileIcon);
        Assert.True(fileItem.ShowFallbackFileGlyph);

        await fileItem.LoadFileIconAsync();
        await fileItem.LoadFileIconAsync(); // idempotent

        Assert.Same(expectedIcon, fileItem.FileIcon);
        Assert.True(fileItem.HasFileIcon);
        Assert.False(fileItem.ShowFallbackFileGlyph);
        Assert.Single(loader.LoadRequests);
        Assert.Equal((@"C:\Temp\report.pdf", false), loader.LoadRequests[0]);

        // Fallback Icons.App leaves the crisp fallback glyph active
        ClipboardEntry missingEntry = ClipboardEntry.CreateFiles([@"C:\Temp\deleted.missing"]);
        ClipboardPopupItemViewModel missingItem = new(missingEntry, DateTimeOffset.Now, loader);
        await missingItem.LoadFileIconAsync();
        Assert.Null(missingItem.FileIcon);
        Assert.True(missingItem.ShowFallbackFileGlyph);

        // Non-file entries never invoke IImageLoader
        int requestsBeforeText = loader.LoadRequests.Count;
        ClipboardPopupItemViewModel textItem = new(ClipboardEntry.CreateText("hello"), DateTimeOffset.Now, loader);
        await textItem.LoadFileIconAsync();
        Assert.Equal(requestsBeforeText, loader.LoadRequests.Count);
    }

    [Fact]
    public void PopupViewModel_RefreshItems_FiresSingleBulkResetNotification()
    {
        ClipboardHistoryStore store = new();
        store.AddOrPromote(ClipboardEntry.CreateText("one"));
        store.AddOrPromote(ClipboardEntry.CreateText("two"));
        store.AddOrPromote(ClipboardEntry.CreateText("three"));

        ClipboardPopupViewModel vm = new(
            store,
            () => new StringMatcher(),
            static (_, _, _) => { },
            getImageLoader: () => new FakeImageLoader());

        List<System.Collections.Specialized.NotifyCollectionChangedAction> actions = [];
        vm.Items.CollectionChanged += (_, e) => actions.Add(e.Action);

        vm.ResetAndRefresh(0);

        Assert.Equal(3, vm.Items.Count);
        Assert.Single(actions);
        Assert.Equal(System.Collections.Specialized.NotifyCollectionChangedAction.Reset, actions[0]);

        vm.Detach();
    }

    [Fact]
    public void CreateFrozenThumbnailFromPng_KeepsMediumImagesSharpAndDownscalesLargeImages()
    {
        byte[] mediumPng = CreateValidPngBytes(481, 131);
        byte[] largePng = CreateValidPngBytes(1920, 1080);

        StaThreadHelper.Run(() =>
        {
            BitmapSource? mediumThumb = WpfClipboardPlatformService.CreateFrozenThumbnailFromPng(mediumPng, 481, 131);
            Assert.NotNull(mediumThumb);
            Assert.True(mediumThumb.IsFrozen);
            Assert.Equal(481, mediumThumb.PixelWidth);
            Assert.Equal(131, mediumThumb.PixelHeight);

            BitmapSource? largeThumb = WpfClipboardPlatformService.CreateFrozenThumbnailFromPng(largePng, 1920, 1080);
            Assert.NotNull(largeThumb);
            Assert.True(largeThumb.IsFrozen);
            Assert.InRange(largeThumb.PixelWidth, 350, 520);
            Assert.InRange(largeThumb.PixelHeight, 195, 200);
        });
    }

    [Fact]
    public async Task DisabledPlugin_UsesPluginManagerInitAndDisposeLifecycle()
    {
        FakeClipboardPlatformService platform = new()
        {
            NextReadEntry = ClipboardEntry.CreateText("captured text")
        };
        ClipboardHistoryStore store = new();
        FakeLauncherAPI launcher = new()
        {
            ActiveQueryPluginIds = [PluginMetadataDefinition.Metadata.ID]
        };

        Main plugin = new(platform, enableClipboardMonitor: false, store);
        var metadata = TestFactory.CreateMetadata(
            id: PluginMetadataDefinition.Metadata.ID,
            name: "Clipboard History",
            plugin: plugin,
            actionKeywords: ["cb"],
            disabled: true);

        Flow.Launcher.Core.UserSettings.PluginsSettings pluginsSettings = new()
        {
            Plugins =
            {
                [metadata.ID] = new Flow.Launcher.Core.UserSettings.Plugin
                {
                    ID = metadata.ID,
                    Name = metadata.Name,
                    Version = metadata.Version,
                    ActionKeywords = ["cb"],
                    Disabled = true
                }
            }
        };

        PluginContextServices services = TestFactory.CreateContextServices(
            launcher: launcher,
            storage: new FakeStorageAPI().WithSettings(new ClipboardSettings()));

        await using Flow.Launcher.Core.Plugin.PluginManager manager = new(
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
            [metadata]);
        manager.LoadPlugins(pluginsSettings);
        await manager.InitializePluginsAsync(services);

        // Disabled on startup: plugin is never initialized
        Assert.Empty(manager.GetAllInitializedPlugins());
        Assert.Equal(0, store.Count);

        // Enabling initializes the plugin so captures & live ReQuery work
        Assert.True(await manager.SetPluginDisabledAsync(metadata.ID, disabled: false));
        await plugin.CaptureCurrentClipboardAsync();
        Assert.Equal(1, store.Count);
        Assert.Equal(1, launcher.ReQueryCalls);

        // Pin entry, then disable: DisposeAsync clears all entries (including pinned) and stops capturing
        store.TogglePin(store.GetSnapshot()[0].Id);
        Assert.True(await manager.SetPluginDisabledAsync(metadata.ID, disabled: true));
        Assert.Equal(0, store.Count);

        int requeriesBefore = launcher.ReQueryCalls;
        await plugin.CaptureCurrentClipboardAsync();
        Assert.Equal(0, store.Count);
        Assert.Equal(requeriesBefore, launcher.ReQueryCalls);

        // Re-enabling calls InitAsync cleanly and resumes capturing
        Assert.True(await manager.SetPluginDisabledAsync(metadata.ID, disabled: false));
        await plugin.CaptureCurrentClipboardAsync();
        Assert.Equal(1, store.Count);
        Assert.Equal(requeriesBefore + 1, launcher.ReQueryCalls);
    }

    [Fact]
    public async Task QueryAsync_ReturnsLatestFirst_AndRespectsAutoPasteCopyOnlyPinOverlayAndReQuery()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeClipboardPlatformService platform = new();
        ClipboardHistoryStore store = new();
        ClipboardSettings settings = new() { AutoPaste = true };
        FakeNotificationAPI notifications = new();
        FakeLauncherAPI launcher = new()
        {
            ActiveQueryPluginIds = [PluginMetadataDefinition.Metadata.ID]
        };

        Main plugin = new(platform, enableClipboardMonitor: false, store);
        await plugin.InitAsync(TestFactory.CreateInitContext(
            launcher: launcher,
            storage: new FakeStorageAPI().WithSettings(settings),
            notifications: notifications,
            stringMatcher: new StringMatcher()));

        // Empty query returns empty state
        List<Result> emptyResults = await plugin.QueryAsync(TestFactory.CreateQuery("", actionKeyword: "cb"), ct).ToListAsync(ct);
        Assert.Single(emptyResults);
        Assert.Equal("Clipboard history is empty", emptyResults[0].Title);

        // Add entries (each triggers ReQuery because Clipboard History is active in current query)
        DateTimeOffset t0 = new(2026, 12, 22, 14, 0, 0, TimeSpan.Zero);
        ClipboardEntry first = store.AddOrPromote(ClipboardEntry.CreateText("first text", t0));
        ClipboardEntry second = store.AddOrPromote(ClipboardEntry.CreateText("second text", t0.AddSeconds(10)));
        Assert.Equal(2, launcher.ReQueryCalls);

        List<Result> results = await plugin.QueryAsync(TestFactory.CreateQuery("", actionKeyword: "cb"), ct).ToListAsync(ct);
        Assert.Equal(2, results.Count);
        Assert.Equal("second text", results[0].Title);
        Assert.Equal("first text", results[1].Title);
        Assert.Equal("\uE8C8", results[0].IconOrGlyph);
        Assert.Null(results[0].OverlayImageOrGlyph);
        Assert.True(results[0].Score > results[1].Score);
        Assert.All(results, r => Assert.False(r.AddSelectedCount));

        // Filtered query matches expected entry
        List<Result> filtered = await plugin.QueryAsync(TestFactory.CreateQuery("first", actionKeyword: "cb"), ct).ToListAsync(ct);
        Assert.Single(filtered);
        Assert.Equal("first text", filtered[0].Title);

        // Executing primary action with AutoPaste = true writes clipboard, triggers paste, and refreshes query
        bool hide = await results[1].ExecuteAsync(new ActionContext { ResultPosition = default });
        Assert.True(hide);
        Assert.Single(platform.WrittenEntries);
        Assert.Equal(first.Id, platform.WrittenEntries[0].Id);
        Assert.Single(platform.PasteCalls);
        Assert.True(platform.PasteCalls[0].WaitForMainWindowHide);
        Assert.Equal(3, launcher.ReQueryCalls);

        // CopyAction (Ctrl+C) copies WITHOUT pasting, always shows notification, and refreshes query
        Assert.NotNull(results[0].CopyAction);
        results[0].CopyAction!();
        await Task.Delay(30, ct);
        Assert.Equal(2, platform.WrittenEntries.Count);
        Assert.Equal(second.Id, platform.WrittenEntries[1].Id);
        Assert.Single(platform.PasteCalls); // Still 1 — no paste triggered
        Assert.Single(notifications.Messages);
        Assert.Equal(4, launcher.ReQueryCalls);

        // Context menus when AutoPaste = true omit redundant "Copy to clipboard"
        List<ContextMenuItem> menus =
        [
            .. plugin.LoadContextMenus(results[0], new ActionContext { ResultPosition = default })
        ];
        List<ContextMenuItem> actionMenus = [.. menus.Where(m => !m.IsSeparator)];
        Assert.Equal(3, actionMenus.Count);
        Assert.DoesNotContain(actionMenus, m => m.Header.Contains("Copy to clipboard", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(actionMenus, m => m.Header.Contains("Pin", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(actionMenus, m => m.Header.Contains("Delete", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(actionMenus, m => m.Header.Contains("Clear all", StringComparison.OrdinalIgnoreCase));

        // Pinning keeps the original icon and sets the pin glyph as OverlayImageOrGlyph, and triggers ReQuery
        ContextMenuItem pinMenu = actionMenus.Single(m => m.Header.Contains("Pin", StringComparison.OrdinalIgnoreCase));
        await pinMenu.ExecuteAsync(new ActionContext { ResultPosition = default });
        Assert.Equal(5, launcher.ReQueryCalls);

        List<Result> afterPin = await plugin.QueryAsync(TestFactory.CreateQuery("", actionKeyword: "cb"), ct).ToListAsync(ct);
        Assert.Equal("\uE8C8", afterPin[0].IconOrGlyph);
        Assert.Equal("\uE718", afterPin[0].OverlayImageOrGlyph);

        // AutoPaste = false includes "Paste into previous window" in context menu and copies without pasting on primary action
        settings.AutoPaste = false;
        List<ContextMenuItem> menusNoAutoPaste =
        [
            .. plugin.LoadContextMenus(afterPin[0], new ActionContext { ResultPosition = default })
                .Where(m => !m.IsSeparator)
        ];
        Assert.Equal(4, menusNoAutoPaste.Count);
        Assert.Contains(menusNoAutoPaste, m => m.Header.Contains("Paste into previous window", StringComparison.OrdinalIgnoreCase));

        await afterPin[0].ExecuteAsync(new ActionContext { ResultPosition = default });
        Assert.Single(platform.PasteCalls); // Still 1
        Assert.Equal(6, launcher.ReQueryCalls);

        // When another plugin is active in current query, history updates do NOT trigger ReQuery
        launcher.ActiveQueryPluginIds = ["some-other-plugin"];
        store.AddOrPromote(ClipboardEntry.CreateText("external copy", t0.AddSeconds(30)));
        Assert.Equal(6, launcher.ReQueryCalls);
        Assert.NotNull(afterPin[0].CreateDragData);

        await plugin.DisposeAsync();
    }

    [Fact]
    public void DragDropHelper_CreatesTxtForTextPngForImageAndFiltersExistingFiles()
    {
        using TempDirectory tempDir = new();
        string dragDir = Path.Combine(tempDir.Path, "drag");
        string realFile = Path.Combine(tempDir.Path, "sample.dat");
        File.WriteAllText(realFile, "hello");

        ClipboardDragDropHelper helper = new(dragDir);
        byte[] pngBytes = CreateValidPngBytes(8, 6);

        ClipboardEntry textEntry = ClipboardEntry.CreateText("dragged line 1\nline 2");
        ClipboardEntry imageEntry = ClipboardEntry.CreateImage(pngBytes, 8, 6, thumbnail: null);
        ClipboardEntry filesEntry = ClipboardEntry.CreateFiles([realFile, Path.Combine(tempDir.Path, "missing.dat")]);
        ClipboardEntry missingFilesEntry = ClipboardEntry.CreateFiles([Path.Combine(tempDir.Path, "does-not-exist.dat")]);

        StaThreadHelper.Run(() =>
        {
            // Text -> .txt FileDrop + UnicodeText
            DataObject? textData = helper.CreateDragData(textEntry);
            Assert.NotNull(textData);
            string[] textFiles = Assert.IsType<string[]>(textData.GetData(DataFormats.FileDrop));
            string txtPath = Assert.Single(textFiles);
            Assert.EndsWith(".txt", txtPath, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(txtPath));
            Assert.Equal("dragged line 1\nline 2", File.ReadAllText(txtPath));
            Assert.Equal("dragged line 1\nline 2", textData.GetData(DataFormats.UnicodeText));

            // Re-dragging same entry reuses the same temp file
            DataObject? textDataAgain = helper.CreateDragData(textEntry);
            string[] textFilesAgain = Assert.IsType<string[]>(textDataAgain!.GetData(DataFormats.FileDrop));
            Assert.Equal(txtPath, Assert.Single(textFilesAgain));

            // Image -> .png FileDrop matching stored PNG bytes
            DataObject? imageData = helper.CreateDragData(imageEntry);
            Assert.NotNull(imageData);
            string[] imageFiles = Assert.IsType<string[]>(imageData.GetData(DataFormats.FileDrop));
            string pngPath = Assert.Single(imageFiles);
            Assert.EndsWith(".png", pngPath, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(pngPath));
            Assert.Equal(pngBytes, File.ReadAllBytes(pngPath));

            // Files -> only existing paths included
            DataObject? filesData = helper.CreateDragData(filesEntry);
            Assert.NotNull(filesData);
            string[] droppedFiles = Assert.IsType<string[]>(filesData.GetData(DataFormats.FileDrop));
            Assert.Equal([realFile], droppedFiles);

            // All missing files -> null
            Assert.Null(helper.CreateDragData(missingFilesEntry));

            // Pruning removes temp files for evicted/deleted entries while keeping active ones
            helper.PruneRemovedEntries([imageEntry.Id]);
            Assert.False(File.Exists(txtPath));
            Assert.True(File.Exists(pngPath));

            // Simulate a leftover file from a previous crashed run (untracked by helper)
            string crashLeftover = Path.Combine(dragDir, "clipboard_20250101_000000_aaaaaa.png");
            File.WriteAllBytes(crashLeftover, pngBytes);
            Assert.True(File.Exists(crashLeftover));

            // Cleanup sweeps both tracked files and untracked crash leftovers without touching original user files
            helper.CleanupTempFiles();
            Assert.False(File.Exists(pngPath));
            Assert.False(File.Exists(crashLeftover));
            Assert.False(Directory.Exists(dragDir));
            Assert.True(File.Exists(realFile));
        });
    }

    [Fact]
    public void AdminHelperProtocol_RoundTripsSimulatePasteMessage()
    {
        AdminHelperMessage simulatePaste = new()
        {
            Type = AdminHelperMessageType.SimulatePaste
        };

        AdminHelperMessage? roundTrip = AdminHelperProtocol.Deserialize(AdminHelperProtocol.Serialize(simulatePaste));
        Assert.NotNull(roundTrip);
        Assert.Equal(AdminHelperMessageType.SimulatePaste, roundTrip.Type);
    }

    [Fact]
    public async Task WpfClipboardPlatformService_PasteToWindowAsync_DelegatesToClipboardApiAfterWaitingForHide()
    {
        FakeClipboardAPI clipboard = new();
        WpfClipboardPlatformService service = new(new Logger(NullLogger.Instance), clipboard);

        int visibilityChecks = 0;
        await service.PasteToWindowAsync(
            targetForegroundHwnd: 0,
            waitForMainWindowHide: true,
            isMainWindowVisible: () => ++visibilityChecks < 3);

        Assert.Equal(3, visibilityChecks);
        Assert.Equal(1, clipboard.SimulatePasteCalls);
    }
}

using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;
using Flow.Launcher.AdminHelper.IPC;
using Flow.Launcher.Interop;
using Flow.Launcher.Interop.Input;
using Flow.Launcher.Plugin.ColorPicker;
using Flow.Launcher.Plugin.ColorPicker.Core;
using Flow.Launcher.Plugin.ColorPicker.UI;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.Tests.TestUtilities;
using ColorPickerSettings = Flow.Launcher.Plugin.ColorPicker.Settings;

namespace Flow.Launcher.Tests.Plugins.ColorPicker;

public class ColorPickerTests
{
    [Fact]
    public void ColorModel_ConversionsMatchPowerToysReference()
    {
        // Reference color from PowerToys screenshot: #010755 -> rgb(1, 7, 85), hsl(236, 98%, 17%), hsv(236, 99%, 33%)
        ColorModel color = new(1, 7, 85);

        Assert.Equal("#010755", ColorFormatter.Format(color, ColorFormatType.Hex, new ColorFormatOptions(IncludeHashInHex: true, UppercaseHex: false)));
        Assert.Equal("010755", ColorFormatter.Format(color, ColorFormatType.Hex, new ColorFormatOptions(IncludeHashInHex: false, UppercaseHex: false)));
        Assert.Equal("#010755", ColorFormatter.Format(color, ColorFormatType.Hex, new ColorFormatOptions(IncludeHashInHex: true, UppercaseHex: true)));
        Assert.Equal("rgb(1, 7, 85)", ColorFormatter.Format(color, ColorFormatType.Rgb));
        Assert.Equal("hsl(236, 98%, 17%)", ColorFormatter.Format(color, ColorFormatType.Hsl));
        Assert.Equal("hsv(236, 99%, 33%)", ColorFormatter.Format(color, ColorFormatType.Hsv));
        Assert.Equal("cmyk(99%, 92%, 0%, 67%)", ColorFormatter.Format(color, ColorFormatType.Cmyk));
    }

    [Theory]
    [InlineData(255, 0, 0)]
    [InlineData(0, 255, 0)]
    [InlineData(0, 0, 255)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(128, 128, 128)]
    [InlineData(9, 62, 252)]
    [InlineData(245, 222, 130)]
    public void ColorModel_HsvAndHslAndCmykRoundTripsPreserveRgb(byte r, byte g, byte b)
    {
        ColorModel original = new(r, g, b);

        var (hh, hs, hl) = original.ToHsl();
        ColorModel fromHsl = ColorModel.FromHsl(hh, hs, hl);
        Assert.InRange(Math.Abs(fromHsl.R - r), 0, 1);
        Assert.InRange(Math.Abs(fromHsl.G - g), 0, 1);
        Assert.InRange(Math.Abs(fromHsl.B - b), 0, 1);

        var (vh, vs, vv) = original.ToHsv();
        ColorModel fromHsv = ColorModel.FromHsv(vh, vs, vv);
        Assert.InRange(Math.Abs(fromHsv.R - r), 0, 1);
        Assert.InRange(Math.Abs(fromHsv.G - g), 0, 1);
        Assert.InRange(Math.Abs(fromHsv.B - b), 0, 1);

        var (c, m, y, k) = original.ToCmyk();
        ColorModel fromCmyk = ColorModel.FromCmyk(c, m, y, k);
        Assert.InRange(Math.Abs(fromCmyk.R - r), 0, 1);
        Assert.InRange(Math.Abs(fromCmyk.G - g), 0, 1);
        Assert.InRange(Math.Abs(fromCmyk.B - b), 0, 1);
    }

    [Theory]
    [InlineData("#093efc", 9, 62, 252, 255)]
    [InlineData("#093EFC", 9, 62, 252, 255)]
    [InlineData("#f0a", 255, 0, 170, 255)]
    [InlineData("#f0a8", 255, 0, 170, 136)]
    [InlineData("#01075580", 1, 7, 85, 128)]
    [InlineData("rgb(1, 7, 85)", 1, 7, 85, 255)]
    [InlineData("rgb(1 7 85)", 1, 7, 85, 255)]
    [InlineData("rgba(1, 7, 85, 0.5)", 1, 7, 85, 128)]
    [InlineData("rgb(100%, 0%, 50%)", 255, 0, 128, 255)]
    [InlineData("hsl(0, 100%, 50%)", 255, 0, 0, 255)]
    [InlineData("hsv(120, 100%, 100%)", 0, 255, 0, 255)]
    [InlineData("cmyk(100%, 0%, 0%, 0%)", 0, 255, 255, 255)]
    [InlineData("vec4(1.0, 0.0, 0.0, 1.0)", 255, 0, 0, 255)]
    public void ColorParser_TryParseStrict_ParsesValidColorLiterals(string input, byte r, byte g, byte b, byte a)
    {
        Assert.True(ColorParser.TryParseStrict(input, out ColorModel parsed));
        Assert.Equal(new ColorModel(r, g, b, a), parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("facade")]
    [InlineData("coffee")]
    [InlineData("123456")]
    [InlineData("0x093efc")]
    [InlineData("blue")]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("#gggggg")]
    [InlineData("rgb(256, 0, 0)")]
    [InlineData("rgb(-1, 0, 0)")]
    [InlineData("hsl(0, 101%, 50%)")]
    public void ColorParser_TryParseStrict_RejectsNonColorOrAmbiguousInputs(string input)
    {
        Assert.False(ColorParser.TryParseStrict(input, out _));
    }

    [Theory]
    [InlineData("093efc", 9, 62, 252)]
    [InlineData("blue", 0, 0, 255)]
    [InlineData("Cornflower Blue", 100, 149, 237)]
    [InlineData("rebeccapurple", 102, 51, 153)]
    [InlineData("darkgrey", 169, 169, 169)]
    public void ColorParser_TryParseRelaxed_AcceptsBareHexAndNamedColors(string input, byte r, byte g, byte b)
    {
        Assert.True(ColorParser.TryParseRelaxed(input, out ColorModel parsed));
        Assert.Equal(new ColorModel(r, g, b), parsed);
    }

    [Fact]
    public void ColorNameHelper_IdentifiesPowerToysHslColorNames()
    {
        Assert.Equal("Blue", ColorNameHelper.GetNearestColorName(new ColorModel(9, 62, 252)));
        Assert.Equal("Dark Blue", ColorNameHelper.GetNearestColorName(new ColorModel(1, 7, 85)));
        Assert.Equal("Black", ColorNameHelper.GetNearestColorName(new ColorModel(7, 7, 8)));
        Assert.Equal("Red", ColorNameHelper.GetNearestColorName(new ColorModel(255, 0, 0)));
        Assert.Equal("White", ColorNameHelper.GetNearestColorName(new ColorModel(255, 255, 255)));
        Assert.Equal("Gray", ColorNameHelper.GetNearestColorName(new ColorModel(128, 128, 128)));
        Assert.Equal("Light Gray", ColorNameHelper.GetNearestColorName(new ColorModel(200, 200, 200)));
        Assert.Equal("Dark Gray", ColorNameHelper.GetNearestColorName(new ColorModel(70, 70, 70)));
    }

    [Fact]
    public void ColorPickerSession_SmoothScrollAccumulatesTouchpadDeltas()
    {
        int acc = 0;

        // Small precision touchpad deltas should not trigger until reaching 120
        Assert.Equal(0, ColorPickerSession.AccumulateWheelDelta(ref acc, 30));
        Assert.Equal(0, ColorPickerSession.AccumulateWheelDelta(ref acc, 40));
        Assert.Equal(0, ColorPickerSession.AccumulateWheelDelta(ref acc, 40));
        Assert.Equal(1, ColorPickerSession.AccumulateWheelDelta(ref acc, 20)); // total 130 -> 1 step, 10 remainder
        Assert.Equal(10, acc);

        // Reversing direction clears positive remainder immediately
        Assert.Equal(0, ColorPickerSession.AccumulateWheelDelta(ref acc, -50));
        Assert.Equal(-50, acc);
        Assert.Equal(-1, ColorPickerSession.AccumulateWheelDelta(ref acc, -70));
        Assert.Equal(0, acc);

        // Standard discrete mouse wheel detent triggers 1 step immediately
        Assert.Equal(1, ColorPickerSession.AccumulateWheelDelta(ref acc, 120));
        Assert.Equal(0, acc);
    }

    [Fact]
    public void AdminHelperProtocol_RoundTripsInputCaptureMessages()
    {
        AdminHelperMessage setCapture = new()
        {
            Type = AdminHelperMessageType.SetInputCapture,
            Enabled = true,
            CaptureMouse = true,
            CaptureKeys = [(int)Key.Escape, (int)Key.Enter, (int)Key.Left]
        };
        AdminHelperMessage? roundTripSet = AdminHelperProtocol.Deserialize(AdminHelperProtocol.Serialize(setCapture));
        Assert.NotNull(roundTripSet);
        Assert.Equal(AdminHelperMessageType.SetInputCapture, roundTripSet.Type);
        Assert.True(roundTripSet.Enabled);
        Assert.True(roundTripSet.CaptureMouse);
        Assert.NotNull(roundTripSet.CaptureKeys);
        Assert.Equal([(int)Key.Escape, (int)Key.Enter, (int)Key.Left], roundTripSet.CaptureKeys);

        AdminHelperMessage mouseBtn = new()
        {
            Type = AdminHelperMessageType.CapturedMouseButton,
            MouseButton = (int)CapturedMouseButton.Middle,
            IsDown = true,
            X = 320,
            Y = 240
        };
        AdminHelperMessage? roundTripBtn = AdminHelperProtocol.Deserialize(AdminHelperProtocol.Serialize(mouseBtn));
        Assert.NotNull(roundTripBtn);
        Assert.Equal(AdminHelperMessageType.CapturedMouseButton, roundTripBtn.Type);
        Assert.Equal((int)CapturedMouseButton.Middle, roundTripBtn.MouseButton);
        Assert.True(roundTripBtn.IsDown);
        Assert.Equal(320, roundTripBtn.X);
        Assert.Equal(240, roundTripBtn.Y);

        AdminHelperMessage wheel = new()
        {
            Type = AdminHelperMessageType.CapturedMouseWheel,
            WheelDelta = -120,
            X = 100,
            Y = 200
        };
        AdminHelperMessage? roundTripWheel = AdminHelperProtocol.Deserialize(AdminHelperProtocol.Serialize(wheel));
        Assert.NotNull(roundTripWheel);
        Assert.Equal(AdminHelperMessageType.CapturedMouseWheel, roundTripWheel.Type);
        Assert.Equal(-120, roundTripWheel.WheelDelta);

        AdminHelperMessage keyDown = new()
        {
            Type = AdminHelperMessageType.CapturedKeyDown,
            MainKey = (int)Key.OemPlus,
            Modifiers = (int)ModifierKeys.Shift
        };
        AdminHelperMessage? roundTripKey = AdminHelperProtocol.Deserialize(AdminHelperProtocol.Serialize(keyDown));
        Assert.NotNull(roundTripKey);
        Assert.Equal(AdminHelperMessageType.CapturedKeyDown, roundTripKey.Type);
        Assert.Equal((int)Key.OemPlus, roundTripKey.MainKey);
        Assert.Equal((int)ModifierKeys.Shift, roundTripKey.Modifiers);

        AdminHelperMessage moveCursor = new()
        {
            Type = AdminHelperMessageType.MoveCursor,
            X = -1,
            Y = 1
        };
        AdminHelperMessage? roundTripMove = AdminHelperProtocol.Deserialize(AdminHelperProtocol.Serialize(moveCursor));
        Assert.NotNull(roundTripMove);
        Assert.Equal(AdminHelperMessageType.MoveCursor, roundTripMove.Type);
        Assert.Equal(-1, roundTripMove.X);
        Assert.Equal(1, roundTripMove.Y);
    }

    [Fact]
    public void MouseManager_ScrollCatcherWindow_PreservesFocusRejectsDirectManipulationAndCapturesFallbackWheel()
    {
        nint foregroundBefore = WindowHelper.GetForegroundWindow();
        using ScreenColorSampler sampler = new();
        var (x, y) = ScreenColorSampler.GetCursorPosition();
        var colorBefore = sampler.GetPixelColor(x, y);

        using MouseManager manager = new();
        CapturedMouseWheelEvent? receivedWheel = null;
        using ManualResetEventSlim wheelReceived = new(false);
        manager.OnMouseWheel += e =>
        {
            receivedWheel = e;
            wheelReceived.Set();
            return true;
        };

        manager.SetEnabled(true);
        nint catcherHwnd = manager.CatcherWindowHandle;
        Assert.NotEqual(0, catcherHwnd);
        Assert.Equal(foregroundBefore, WindowHelper.GetForegroundWindow());

        // Excluded from capture and layered so sampled pixel color is unchanged
        Assert.Equal(colorBefore, sampler.GetPixelColor(x, y));

        // Hit-testing hits the catcher window without activating it and rejects DirectManipulation (DM_POINTERHITTEST)
        Assert.Equal(1, SendMessageW(catcherHwnd, 0x0084 /* WM_NCHITTEST */, 0, 0)); // HTCLIENT
        Assert.Equal(3, SendMessageW(catcherHwnd, 0x0021 /* WM_MOUSEACTIVATE */, 0, 0)); // MA_NOACTIVATE
        Assert.Equal(0, SendMessageW(catcherHwnd, 0x0250 /* DM_POINTERHITTEST */, 0, 0));
        Assert.Equal(foregroundBefore, WindowHelper.GetForegroundWindow());

        // Direct fallback WM_MOUSEWHEEL (such as Precision Touchpad bypassing WH_MOUSE_LL) is delivered with signed delta & coords
        short expectedDelta = -45;
        short expectedX = -120;
        short expectedY = 340;
        nuint wParam = (nuint)(ushort)expectedDelta << 16;
        nint lParam = (nint)(((uint)(ushort)expectedY << 16) | (ushort)expectedX);
        Assert.Equal(0, SendMessageW(catcherHwnd, 0x020A /* WM_MOUSEWHEEL */, wParam, lParam));

        Assert.True(wheelReceived.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(new CapturedMouseWheelEvent(expectedDelta, expectedX, expectedY), receivedWheel);

        manager.SetEnabled(false);
        Assert.Equal(0, manager.CatcherWindowHandle);
        Assert.Equal(foregroundBefore, WindowHelper.GetForegroundWindow());

        // Re-enabling in a new session recreates and cleanly destroys the catcher window without leaking
        manager.SetEnabled(true);
        nint secondCatcherHwnd = manager.CatcherWindowHandle;
        Assert.NotEqual(0, secondCatcherHwnd);
        manager.SetEnabled(false);
        Assert.Equal(0, manager.CatcherWindowHandle);
        Assert.Equal(foregroundBefore, WindowHelper.GetForegroundWindow());
    }

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [Fact]
    public void ColorPickerSession_InputCaptureDrivenSession_PreservesForegroundWindowAndHandlesInput()
    {
        StaThreadHelper.Run(() =>
        {
            nint foregroundBefore = WindowHelper.GetForegroundWindow();

            // Middle-click copies without altering foreground window and disposes the capture handle
            FakeInputCaptureAPI middleCapture = new();
            ColorPickResult? middleResult = null;
            using (ColorPickerSession session = new(new ColorPickerSettings(), middleCapture, r => middleResult = r))
            {
                session.Start();
                Assert.True(middleCapture.IsCapturing);
                Assert.True(middleCapture.LastOptions.CaptureMouse);
                Assert.Equal(ColorPickerSession.BaseInterceptedKeys, middleCapture.LastOptions.InterceptedKeys);
                Assert.True(session.IsActive);
                Assert.Equal(foregroundBefore, WindowHelper.GetForegroundWindow());

                // Arrow keys are not intercepted while magnifier is hidden
                Assert.DoesNotContain(Key.Left, middleCapture.LastOptions.InterceptedKeys!);
                Assert.DoesNotContain(Key.Right, middleCapture.LastOptions.InterceptedKeys!);
                Assert.DoesNotContain(Key.Up, middleCapture.LastOptions.InterceptedKeys!);
                Assert.DoesNotContain(Key.Down, middleCapture.LastOptions.InterceptedKeys!);

                // Wheel zoom stays non-activating and enables arrow key interception while magnifier is visible
                middleCapture.RaiseWheel(120);
                FlushDispatcher();
                Assert.Equal(foregroundBefore, WindowHelper.GetForegroundWindow());
                Assert.Equal(ColorPickerSession.MagnifierInterceptedKeys, middleCapture.LastOptions.InterceptedKeys);

                // Zooming further in does not redundantly re-send capture options
                int optionsUpdatesWhenVisible = middleCapture.OptionsHistory.Count;
                middleCapture.RaiseWheel(120);
                FlushDispatcher();
                Assert.Equal(optionsUpdatesWhenVisible, middleCapture.OptionsHistory.Count);

                // Zooming back out to 1x hides magnifier and releases arrow keys back to focused app
                middleCapture.RaiseWheel(-120);
                middleCapture.RaiseWheel(-120);
                FlushDispatcher();
                Assert.Equal(ColorPickerSession.BaseInterceptedKeys, middleCapture.LastOptions.InterceptedKeys);

                // Middle-click down+up completes with CopyOnly
                middleCapture.RaiseMouseButton(CapturedMouseButton.Middle, isDown: true, 10, 10);
                middleCapture.RaiseMouseButton(CapturedMouseButton.Middle, isDown: false, 10, 10);
                FlushDispatcher();

                Assert.NotNull(middleResult);
                Assert.Equal(ColorPickOutcome.CopyOnly, middleResult.Value.Outcome);
                Assert.False(session.IsActive);
                Assert.True(middleCapture.Disposed);
                Assert.Equal(foregroundBefore, WindowHelper.GetForegroundWindow());
            }

            // Left-click completes with CopyAndOpenEditor
            FakeInputCaptureAPI leftCapture = new();
            ColorPickResult? leftResult = null;
            using (ColorPickerSession session = new(new ColorPickerSettings(), leftCapture, r => leftResult = r))
            {
                session.Start();
                leftCapture.RaiseMouseButton(CapturedMouseButton.Left, isDown: true, 15, 15);
                leftCapture.RaiseMouseButton(CapturedMouseButton.Left, isDown: false, 15, 15);
                FlushDispatcher();

                Assert.NotNull(leftResult);
                Assert.Equal(ColorPickOutcome.CopyAndOpenEditor, leftResult.Value.Outcome);
                Assert.True(leftCapture.Disposed);
            }

            // Escape cancels cleanly without altering focus
            FakeInputCaptureAPI escCapture = new();
            ColorPickResult? escResult = null;
            using (ColorPickerSession session = new(new ColorPickerSettings(), escCapture, r => escResult = r))
            {
                session.Start();
                escCapture.RaiseKeyDown(Key.Escape);
                FlushDispatcher();

                Assert.NotNull(escResult);
                Assert.Equal(ColorPickOutcome.Cancelled, escResult.Value.Outcome);
                Assert.True(escCapture.Disposed);
                Assert.Equal(foregroundBefore, WindowHelper.GetForegroundWindow());
            }

            // Capture start failure cancels cleanly instead of leaving an active session
            FakeInputCaptureAPI failingCapture = new() { ThrowOnStart = true };
            ColorPickResult? failResult = null;
            using (ColorPickerSession session = new(new ColorPickerSettings(), failingCapture, r => failResult = r))
            {
                session.Start();

                Assert.NotNull(failResult);
                Assert.Equal(ColorPickOutcome.Cancelled, failResult.Value.Outcome);
                Assert.False(session.IsActive);
            }

            // Unexpected helper disconnect cancels the active session cleanly
            FakeInputCaptureAPI disconnectCapture = new();
            ColorPickResult? disconnectResult = null;
            using (ColorPickerSession session = new(new ColorPickerSettings(), disconnectCapture, r => disconnectResult = r))
            {
                session.Start();
                disconnectCapture.RaiseCancelled();
                FlushDispatcher();

                Assert.NotNull(disconnectResult);
                Assert.Equal(ColorPickOutcome.Cancelled, disconnectResult.Value.Outcome);
                Assert.False(session.IsActive);
                Assert.Equal(foregroundBefore, WindowHelper.GetForegroundWindow());
            }
        });
    }

    [Fact]
    public void ColorSwatchHelper_ReturnsFrozenCachedImageSource()
    {
        ColorModel color = new(9, 62, 252);
        var first = ColorSwatchHelper.CreateSwatchIcon(color);
        var second = ColorSwatchHelper.CreateSwatchIcon(color);

        Assert.True(first.IsFrozen);
        Assert.Same(first, second);
    }

    [Fact]
    public void ColorShadesHelper_GeneratesFiveOrderedShadesAroundCenter()
    {
        ColorModel center = new(1, 7, 85);
        ColorModel[] shades = ColorShadesHelper.GenerateShades(center);

        Assert.Equal(5, shades.Length);
        Assert.Equal(center, shades[2]);
        Assert.True(shades[0].ToHsl().L > shades[1].ToHsl().L);
        Assert.True(shades[1].ToHsl().L > shades[2].ToHsl().L);
        Assert.True(shades[2].ToHsl().L > shades[3].ToHsl().L);
        Assert.True(shades[3].ToHsl().L > shades[4].ToHsl().L);
    }

    [Fact]
    public void Settings_HistoryDeduplicatesAndCapsAtMaxCount()
    {
        ColorPickerSettings settings = new();
        for (int i = 0; i < ColorPickerSettings.MaxHistoryCount + 5; i++)
            settings.AddToHistory(new ColorModel((byte)i, 10, 20));

        Assert.Equal(ColorPickerSettings.MaxHistoryCount, settings.ColorHistory.Count);

        ColorModel repeated = new(10, 10, 20);
        settings.AddToHistory(repeated);
        Assert.Equal(ColorPickerSettings.MaxHistoryCount, settings.ColorHistory.Count);
        Assert.Equal("#0A0A14", settings.ColorHistory[0]);
    }

    [Fact]
    public void Plugin_RegistersDefaultWinShiftCGlobalHotkey()
    {
        Main plugin = new();
        HotkeyInfo hotkey = Assert.Single(plugin.RegisterHotkeys());

        GlobalHotkeyInfo global = Assert.IsType<GlobalHotkeyInfo>(hotkey);
        Assert.Equal(Main.ActivateHotkeyId, global.Id);
        Assert.Equal(new Hotkey(Key.C, ModifierKeys.Windows | ModifierKeys.Shift), global.DefaultHotkey);
    }

    [Fact]
    public void Plugin_DefaultActionKeywordsIncludeGlobalAndColor()
    {
        Assert.True(PluginMetadataDefinition.Metadata.GlobalQueryEnabled);
        Assert.Equal(["color"], PluginMetadataDefinition.Metadata.ActionKeywords);
    }

    [Fact]
    public async Task Plugin_QueryAsync_SupportsActionKeywordAndFuzzyNamedColors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Main plugin = new();
        await plugin.InitAsync(TestFactory.CreateInitContext(
            storage: new FakeStorageAPI().WithSettings(new ColorPickerSettings())));

        // Empty action keyword shows picker and editor actions on top, followed by all unique named colors
        List<Result> emptyResults = await CollectAsync(plugin.QueryAsync(CreateQuery("", actionKeyword: "color"), ct));
        Assert.True(emptyResults.Count > 2);
        Assert.Equal("Pick Color from Screen", emptyResults[0].Title);
        Assert.False(emptyResults[0].AddSelectedCount);
        Assert.Equal("Open Color Picker Editor", emptyResults[1].Title);
        Assert.False(emptyResults[1].AddSelectedCount);
        Assert.True(emptyResults[0].Score > emptyResults[1].Score);
        Assert.True(emptyResults[1].Score > emptyResults[2].Score);
        Assert.Contains(emptyResults, r => r.Title == "#0000ff" && r.SubTitle.Contains("Blue"));
        Assert.All(emptyResults.Skip(2), r =>
        {
            Assert.Equal(0, r.Score);
            Assert.False(r.AddSelectedCount);
        });

        // Strict literals under 'color' action keyword
        List<Result> hexResults = await CollectAsync(plugin.QueryAsync(CreateQuery("#093efc", actionKeyword: "color"), ct));
        Result hexResult = Assert.Single(hexResults);
        Assert.Equal("#093efc", hexResult.Title);
        Assert.Equal((true, "#093efc"), hexResult.AutocompleteText);
        Assert.Contains("Blue", hexResult.SubTitle);
        Assert.True(hexResult.AddSelectedCount);
        Assert.NotNull(hexResult.Icon);
        Assert.True(hexResult.Icon.IsFrozen);
        Assert.NotNull(hexResult.PreviewPanel);

        List<Result> rgbResults = await CollectAsync(plugin.QueryAsync(CreateQuery("rgb(1, 7, 85)", actionKeyword: "color"), ct));
        Result rgbResult = Assert.Single(rgbResults);
        Assert.Equal("#010755", rgbResult.Title);
        Assert.Equal((true, "#010755"), rgbResult.AutocompleteText);
        Assert.True(rgbResult.AddSelectedCount);
        Assert.NotNull(rgbResult.Action);

        // Named color exact & fuzzy search under 'color' action keyword include user selected count
        List<Result> namedResults = await CollectAsync(plugin.QueryAsync(CreateQuery("blue", actionKeyword: "color"), ct));
        Assert.NotEmpty(namedResults);
        Assert.Contains(namedResults, r => r.Title == "#0000ff" && r.AddSelectedCount);
        Assert.All(namedResults, r => Assert.True(r.AddSelectedCount));

        List<Result> fuzzyNamedResults = await CollectAsync(plugin.QueryAsync(CreateQuery("crnblue", actionKeyword: "color"), ct));
        Assert.Contains(fuzzyNamedResults, r => r.SubTitle.Contains("Cornflower Blue") && r.AddSelectedCount);

        // Action results are NOT returned for non-empty specific action keyword queries
        List<Result> keywordEyedrop = await CollectAsync(plugin.QueryAsync(CreateQuery("eyedropper", actionKeyword: "color"), ct));
        Assert.DoesNotContain(keywordEyedrop, r => r.Title == "Pick Color from Screen");
        Assert.DoesNotContain(keywordEyedrop, r => r.Title == "Open Color Picker Editor");

        // Global queries match strict color literals only (no action results or named colors)
        Result globalHex = Assert.Single(await CollectAsync(plugin.QueryAsync(CreateQuery("#093efc"), ct)));
        Assert.Equal("#093efc", globalHex.Title);
        Assert.True(globalHex.AddSelectedCount);

        Assert.Empty(await CollectAsync(plugin.QueryAsync(CreateQuery("eyedropper"), ct)));
        Assert.Empty(await CollectAsync(plugin.QueryAsync(CreateQuery("colorpicker"), ct)));
        Assert.Empty(await CollectAsync(plugin.QueryAsync(CreateQuery("color blue"), ct)));
        Assert.Empty(await CollectAsync(plugin.QueryAsync(CreateQuery("blue"), ct)));
        Assert.Empty(await CollectAsync(plugin.QueryAsync(CreateQuery("notepad"), ct)));
    }

    [Fact]
    public void EditorViewModel_FineTuneSyncsHsvRgbAndHexAndCommitsToHistory()
    {
        ColorPickerSettings settings = new();
        List<string> copied = [];
        bool saved = false;

        ColorEditorViewModel vm = new(settings, copied.Add, () => saved = true);
        vm.SelectColor(new ColorModel(1, 7, 85), addToHistory: true);

        Assert.Equal(5, vm.FormatItems.Count);
        Assert.Equal("#010755", vm.FormatItems[0].Value);
        Assert.Single(vm.HistoryItems);
        Assert.True(vm.HistoryItems[0].IsSelected);

        vm.OpenFineTune();
        Assert.True(vm.IsFineTuneOpen);
        Assert.Equal("1", vm.EditRText);
        Assert.Equal("7", vm.EditGText);
        Assert.Equal("85", vm.EditBText);
        Assert.Equal("010755", vm.EditHexText);

        vm.EditHexText = "ff8800";
        Assert.Equal("255", vm.EditRText);
        Assert.Equal("136", vm.EditGText);
        Assert.Equal("0", vm.EditBText);

        vm.CommitFineTune();
        Assert.False(vm.IsFineTuneOpen);
        Assert.Equal(new ColorModel(255, 136, 0), vm.SelectedColor);
        Assert.Equal(2, vm.HistoryItems.Count);
        Assert.True(saved);
    }

    [Fact]
    public void EditorViewModel_HistoryPaginationNavigatesAndClampsPages()
    {
        ColorPickerSettings settings = new();
        for (int i = 0; i < 8; i++)
            settings.AddToHistory(new ColorModel((byte)(i * 20), 50, 100));

        ColorEditorViewModel vm = new(settings, _ => { }, () => { });
        vm.SelectColor(new ColorModel(140, 50, 100), addToHistory: false);

        Assert.Equal(0, vm.HistoryPageIndex);
        Assert.Equal(2, vm.HistoryPageCount);
        Assert.False(vm.CanGoPrevHistoryPage);
        Assert.True(vm.CanGoNextHistoryPage);
        Assert.Equal(ColorEditorViewModel.HistoryPageSize, vm.HistoryItems.Count);

        vm.NextHistoryPage();
        Assert.Equal(1, vm.HistoryPageIndex);
        Assert.True(vm.CanGoPrevHistoryPage);
        Assert.False(vm.CanGoNextHistoryPage);
        Assert.Equal(2, vm.HistoryItems.Count);

        // Removing the remaining items on page 2 clamps back to page 1
        vm.RemoveHistoryItem(vm.HistoryItems[0]);
        Assert.Single(vm.HistoryItems);
        vm.RemoveHistoryItem(vm.HistoryItems[0]);
        Assert.Equal(0, vm.HistoryPageIndex);
        Assert.Equal(1, vm.HistoryPageCount);
        Assert.False(vm.CanGoNextHistoryPage);
        Assert.Equal(ColorEditorViewModel.HistoryPageSize, vm.HistoryItems.Count);

        // Adding a new color resets pagination back to page 0
        vm.SelectColor(new ColorModel(255, 0, 0), addToHistory: true);
        Assert.Equal(0, vm.HistoryPageIndex);
        Assert.Equal(2, vm.HistoryPageCount);
        Assert.Equal(new ColorModel(255, 0, 0), vm.HistoryItems[0].Color);
    }

    private static Query CreateQuery(string search, string actionKeyword = "") => new()
    {
        OriginalQuery = string.IsNullOrEmpty(actionKeyword) ? search : $"{actionKeyword} {search}".TrimEnd(),
        Search = search,
        ActionKeyword = actionKeyword,
        IsReQuery = false
    };

    private static async Task<List<Result>> CollectAsync(IAsyncEnumerable<Result> stream)
    {
        List<Result> results = [];
        await foreach (Result item in stream)
            results.Add(item);
        return results;
    }

    private static void FlushDispatcher()
    {
        DispatcherFrame frame = new();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}

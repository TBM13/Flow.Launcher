using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Flow.Launcher.Helper;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.UI;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Helper;

public class ResultContextMenuHelperTests
{
    [Fact]
    public void PopulateItems_TrimsRedundantSeparatorsAndMapsIconHotkeyToolTipAndSubItems()
    {
        StaThreadHelper.Run(() =>
        {
            ContextMenu menu = new();
            List<string> invoked = [];

            ResultHotkeyInfo hotkeyInfo = new()
            {
                Id = "test.hotkey",
                Name = "Test",
                DefaultHotkey = new(Key.Return, ModifierKeys.Control | ModifierKeys.Shift)
            };

            ContextMenuItem[] items =
            [
                ContextMenuItem.Separator,
                new ContextMenuItem
                {
                    Header = "Run as administrator",
                    Glyph = "\uE7EF",
                    ToolTip = "Elevate",
                    Hotkey = hotkeyInfo
                },
                new ContextMenuItem
                {
                    Header = "Copy",
                    Glyph = "\uE8C8",
                    InputGestureText = "Ctrl+C",
                    Hotkey = hotkeyInfo
                },
                ContextMenuItem.Separator,
                ContextMenuItem.Separator,
                new ContextMenuItem
                {
                    Header = "More",
                    SubItems =
                    [
                        ContextMenuItem.Separator,
                        new ContextMenuItem { Header = "Sub Action", Glyph = "\uE711" },
                        ContextMenuItem.Separator
                    ]
                },
                ContextMenuItem.Separator
            ];

            ResultContextMenuHelper.PopulateItems(menu.Items, items, item => invoked.Add(item.Header));

            Assert.Equal(4, menu.Items.Count);
            MenuItem first = Assert.IsAssignableFrom<MenuItem>(menu.Items[0]);
            MenuItem second = Assert.IsAssignableFrom<MenuItem>(menu.Items[1]);
            Assert.IsType<Separator>(menu.Items[2]);
            MenuItem parent = Assert.IsAssignableFrom<MenuItem>(menu.Items[3]);

            Assert.Equal("Run as administrator", first.Header);
            Assert.Equal("Elevate", first.ToolTip);
            Assert.Equal(PlacementMode.Right, ToolTipService.GetPlacement(first));
            Assert.Equal(hotkeyInfo.Hotkey.ToDisplayString(), first.InputGestureText);
            Assert.Equal("Ctrl+C", second.InputGestureText);
            FontIcon firstIcon = Assert.IsType<FontIcon>(first.Icon);
            Assert.Equal("\uE7EF", firstIcon.Glyph);

            MenuItem subItem = Assert.IsAssignableFrom<MenuItem>(Assert.Single(parent.Items));
            Assert.Equal("Sub Action", subItem.Header);

            first.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, first));
            subItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, subItem));
            Assert.Equal(["Run as administrator", "Sub Action"], invoked);
        });
    }

    [Fact]
    public void PopulateItems_OnlySeparators_ProducesEmptyMenu()
    {
        StaThreadHelper.Run(() =>
        {
            ContextMenu menu = new();
            ResultContextMenuHelper.PopulateItems(
                menu.Items,
                [ContextMenuItem.Separator, ContextMenuItem.Separator],
                static _ => { });

            Assert.Empty(menu.Items);
        });
    }

    [Fact]
    public void PopulateItems_SupportsLazySubItemsIsBoldIsCheckedAndCheckableStaysOpen()
    {
        StaThreadHelper.Run(() =>
        {
            ContextMenu menu = new();
            int lazyLoadCalls = 0;
            List<string> invoked = [];

            ContextMenuItem[] items =
            [
                new ContextMenuItem
                {
                    Header = "Open_File",
                    IsBold = true,
                    IsCheckable = true,
                    IsChecked = true,
                    StaysOpenOnClick = true
                },
                new ContextMenuItem
                {
                    Header = "Send to",
                    LazySubItems = () =>
                    {
                        lazyLoadCalls++;
                        return
                        [
                            new ContextMenuItem { Header = "Desktop" }
                        ];
                    }
                },
                new ContextMenuItem
                {
                    Header = "Empty Submenu",
                    LazySubItems = static () => []
                }
            ];

            ResultContextMenuHelper.PopulateItems(menu.Items, items, item => invoked.Add(item.Header));

            MenuItem openItem = Assert.IsAssignableFrom<MenuItem>(menu.Items[0]);
            Assert.Equal("Open__File", openItem.Header);
            Assert.Equal(FontWeights.SemiBold, openItem.FontWeight);
            Assert.True(openItem.IsCheckable);
            Assert.True(openItem.IsChecked);
            Assert.True(openItem.StaysOpenOnClick);

            MenuItem sendToItem = Assert.IsAssignableFrom<MenuItem>(menu.Items[1]);
            Assert.False(sendToItem.IsCheckable);
            Assert.False(sendToItem.StaysOpenOnClick);
            Assert.Equal(0, lazyLoadCalls);
            Assert.True(sendToItem.HasItems); // Placeholder ensures WPF renders submenu arrow

            // Trigger SubmenuOpened twice — callback should run only once
            sendToItem.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, sendToItem));
            sendToItem.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, sendToItem));

            Assert.Equal(1, lazyLoadCalls);
            MenuItem desktopItem = Assert.IsAssignableFrom<MenuItem>(Assert.Single(sendToItem.Items));
            Assert.Equal("Desktop", desktopItem.Header);
            desktopItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, desktopItem));
            Assert.Equal(["Desktop"], invoked);

            MenuItem emptySubMenu = Assert.IsAssignableFrom<MenuItem>(menu.Items[2]);
            emptySubMenu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, emptySubMenu));
            MenuItem emptyPlaceholder = Assert.IsAssignableFrom<MenuItem>(Assert.Single(emptySubMenu.Items));
            Assert.False(emptyPlaceholder.IsEnabled);

            // ShowKeyboardFocusVisual inherits from ContextMenu down through submenus
            ResultContextMenuHelper.SetShowKeyboardFocusVisual(menu, true);
            Assert.True(ResultContextMenuHelper.GetShowKeyboardFocusVisual(openItem));
            Assert.True(ResultContextMenuHelper.GetShowKeyboardFocusVisual(desktopItem));

            ResultContextMenuHelper.SetShowKeyboardFocusVisual(menu, false);
            Assert.False(ResultContextMenuHelper.GetShowKeyboardFocusVisual(openItem));
            Assert.False(ResultContextMenuHelper.GetShowKeyboardFocusVisual(desktopItem));
        });
    }

    [Fact]
    public void CenterOnTargetPlacement_CentersHorizontallyAndAlignsVerticallyToMidpoint()
    {
        CustomPopupPlacement[] placements = ResultContextMenuHelper.CenterOnTargetPlacement(
            popupSize: new Size(180, 120),
            targetSize: new Size(400, 58),
            offset: default);

        CustomPopupPlacement placement = Assert.Single(placements);
        Assert.Equal(110, placement.Point.X);
        Assert.Equal(29, placement.Point.Y);
        Assert.Equal(PopupPrimaryAxis.Horizontal, placement.PrimaryAxis);
    }

    [Fact]
    public void SubtractTaskbarFromWorkArea_SubtractsVisibleTaskbarAndIgnoresAutoHideEdge()
    {
        Rect screen = new(0, 0, 1920, 1080);

        // Auto-hidden taskbar (2px edge strip) is ignored
        Assert.Equal(screen, TaskbarHelper.SubtractTaskbarFromWorkArea(screen, new Rect(0, 1078, 1920, 60)));

        // Visible bottom taskbar shrinks usable height to 1020
        Assert.Equal(new Rect(0, 0, 1920, 1020), TaskbarHelper.SubtractTaskbarFromWorkArea(screen, new Rect(0, 1020, 1920, 60)));

        // Visible top / left / right taskbars shrink their respective edges
        Assert.Equal(new Rect(0, 60, 1920, 1020), TaskbarHelper.SubtractTaskbarFromWorkArea(screen, new Rect(0, 0, 1920, 60)));
        Assert.Equal(new Rect(60, 0, 1860, 1080), TaskbarHelper.SubtractTaskbarFromWorkArea(screen, new Rect(0, 0, 60, 1080)));
        Assert.Equal(new Rect(0, 0, 1860, 1080), TaskbarHelper.SubtractTaskbarFromWorkArea(screen, new Rect(1860, 0, 60, 1080)));
    }

    [Fact]
    public void PlaceCenteredAndSubmenuInArea_ClampsAboveVisibleTaskbarAndFlipsSubmenuAtRightEdge()
    {
        Rect usableArea = new(0, 0, 1920, 1020);

        // Tall context menu centered on item near bottom shifts up so bottom aligns with usableArea.Bottom (1020)
        CustomPopupPlacement centered = Assert.Single(ResultContextMenuHelper.PlaceCenteredInArea(
            popupSize: new Size(260, 600),
            targetSize: new Size(600, 50),
            targetScreenOrigin: new Point(400, 600),
            usableArea));
        Assert.Equal(170, centered.Point.X);
        Assert.Equal(1020 - 600 - 600, centered.Point.Y); // screenY = 420, relative to targetY = 600 => -180

        // Submenu near right edge flips left and clamps vertically above taskbar
        CustomPopupPlacement flippedSubmenu = Assert.Single(ResultContextMenuHelper.PlaceSubmenuInArea(
            popupSize: new Size(220, 300),
            parentSize: new Size(260, 40),
            parentScreenOrigin: new Point(1550, 800),
            verticalOffset: -4,
            usableArea));
        Assert.Equal(-220, flippedSubmenu.Point.X); // left of parent
        Assert.Equal(1020 - 300 - 800, flippedSubmenu.Point.Y); // screenY = 720, relative to 800 => -80
    }

    [Fact]
    public void ContextMenuTypeAhead_MatchesIncrementalPrefixAndResetsAfterTimeout()
    {
        StaThreadHelper.Run(() =>
        {
            ContextMenu menu = new();
            ResultContextMenuHelper.PopulateItems(
                menu.Items,
                [
                    new ContextMenuItem { Header = "Abrir" },
                    new ContextMenuItem { Header = "Crear acceso directo" },
                    new ContextMenuItem { Header = "Cortar" },
                    new ContextMenuItem { Header = "Copiar" },
                    new ContextMenuItem { Header = "Disabled Item", IsEnabled = false },
                    new ContextMenuItem { Header = "my_file" }
                ],
                static _ => { });

            PrefixTypeAhead typeAhead = new(timeoutMs: 1000);

            // 'c' jumps to first 'C' item ("Crear acceso directo")
            MenuItem? m1 = FlowNavigationHelper.HandleMenuTypeAheadText(menu, "c", typeAhead, nowMs: 100);
            Assert.Equal("Crear acceso directo", m1?.Header);

            // 'o' extends buffer to "co" -> jumps to first "co" item ("Cortar")
            MenuItem? m2 = FlowNavigationHelper.HandleMenuTypeAheadText(menu, "o", typeAhead, nowMs: 300);
            Assert.Equal("Cortar", m2?.Header);

            // 'p' extends buffer to "cop" -> jumps to "Copiar"
            MenuItem? m3 = FlowNavigationHelper.HandleMenuTypeAheadText(menu, "p", typeAhead, nowMs: 500);
            Assert.Equal("Copiar", m3?.Header);

            // After timeout (> 1000ms), 'c' starts fresh at "Crear acceso directo"
            MenuItem? m4 = FlowNavigationHelper.HandleMenuTypeAheadText(menu, "c", typeAhead, nowMs: 2000);
            Assert.Equal("Crear acceso directo", m4?.Header);

            // Unescaped underscore display text matches "my_"
            typeAhead.Reset();
            MenuItem? m5 = FlowNavigationHelper.HandleMenuTypeAheadText(menu, "my_", typeAhead, nowMs: 3000);
            Assert.Equal("my__file", m5?.Header);

            // Disabled items are skipped
            typeAhead.Reset();
            Assert.Null(FlowNavigationHelper.HandleMenuTypeAheadText(menu, "d", typeAhead, nowMs: 4000));

            // Leading space on fresh search is ignored
            typeAhead.Reset();
            Assert.Null(FlowNavigationHelper.HandleMenuTypeAheadText(menu, " ", typeAhead, nowMs: 5000));
        });
    }

    [Fact]
    public void PopulateItems_FiltersIsExtendedOnlyItemsAcrossRootSubItemsAndLazySubItems()
    {
        StaThreadHelper.Run(() =>
        {
            ContextMenuItem[] items =
            [
                new ContextMenuItem { Header = "Normal" },
                ContextMenuItem.Separator,
                new ContextMenuItem { Header = "Extended Top", IsExtendedOnly = true },
                new ContextMenuItem
                {
                    Header = "Extended-Only Submenu",
                    SubItems = [new ContextMenuItem { Header = "Hidden Child", IsExtendedOnly = true }]
                },
                new ContextMenuItem
                {
                    Header = "Mixed Submenu",
                    SubItems =
                    [
                        new ContextMenuItem { Header = "Always Child" },
                        new ContextMenuItem { Header = "Extended Child", IsExtendedOnly = true }
                    ]
                },
                new ContextMenuItem
                {
                    Header = "Lazy Submenu",
                    LazySubItems = static () =>
                    [
                        new ContextMenuItem { Header = "Lazy Normal" },
                        new ContextMenuItem { Header = "Lazy Extended", IsExtendedOnly = true }
                    ]
                }
            ];

            // Normal mode hides extended-only items and collapses empty submenus / redundant separators
            ContextMenu normalMenu = new();
            ResultContextMenuHelper.PopulateItems(normalMenu.Items, items, static _ => { }, showExtended: false);
            Assert.Equal(4, normalMenu.Items.Count); // Normal, Separator, Mixed Submenu, Lazy Submenu
            MenuItem normalMixed = Assert.IsAssignableFrom<MenuItem>(normalMenu.Items[2]);
            Assert.Equal("Always Child", Assert.IsAssignableFrom<MenuItem>(Assert.Single(normalMixed.Items)).Header);

            MenuItem normalLazy = Assert.IsAssignableFrom<MenuItem>(normalMenu.Items[3]);
            normalLazy.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, normalLazy));
            Assert.Equal("Lazy Normal", Assert.IsAssignableFrom<MenuItem>(Assert.Single(normalLazy.Items)).Header);

            // Extended mode shows all items including extended-only top-level, eager submenu, and lazy submenu items
            ContextMenu extendedMenu = new();
            ResultContextMenuHelper.PopulateItems(extendedMenu.Items, items, static _ => { }, showExtended: true);
            Assert.Equal(6, extendedMenu.Items.Count); // Normal, Separator, Extended Top, Extended-Only Submenu, Mixed Submenu, Lazy Submenu
            MenuItem extendedMixed = Assert.IsAssignableFrom<MenuItem>(extendedMenu.Items[4]);
            Assert.Equal(2, extendedMixed.Items.Count);

            MenuItem extendedLazy = Assert.IsAssignableFrom<MenuItem>(extendedMenu.Items[5]);
            extendedLazy.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, extendedLazy));
            Assert.Equal(2, extendedLazy.Items.Count);
        });
    }

    [Fact]
    public void PopulateItems_BoldParentDoesNotPropagateBoldToSubmenuItems()
    {
        StaThreadHelper.Run(() =>
        {
            ContextMenu menu = new();

            ContextMenuItem[] items =
            [
                new ContextMenuItem
                {
                    Header = "Open with",
                    IsBold = true,
                    SubItems =
                    [
                        new ContextMenuItem { Header = "Normal Child" },
                        new ContextMenuItem { Header = "Bold Child", IsBold = true }
                    ]
                },
                new ContextMenuItem
                {
                    Header = "Lazy Open with",
                    IsBold = true,
                    LazySubItems = static () =>
                    [
                        new ContextMenuItem { Header = "Lazy Normal Child" },
                        new ContextMenuItem { Header = "Lazy Bold Child", IsBold = true }
                    ]
                },
                new ContextMenuItem
                {
                    Header = "Lazy Empty",
                    IsBold = true,
                    LazySubItems = static () => []
                }
            ];

            ResultContextMenuHelper.PopulateItems(menu.Items, items, static _ => { });

            MenuItem eagerParent = Assert.IsAssignableFrom<MenuItem>(menu.Items[0]);
            Assert.Equal(FontWeights.SemiBold, eagerParent.FontWeight);
            MenuItem normalChild = Assert.IsAssignableFrom<MenuItem>(eagerParent.Items[0]);
            MenuItem boldChild = Assert.IsAssignableFrom<MenuItem>(eagerParent.Items[1]);
            Assert.Equal(FontWeights.Normal, normalChild.FontWeight);
            Assert.Equal(FontWeights.SemiBold, boldChild.FontWeight);

            MenuItem lazyParent = Assert.IsAssignableFrom<MenuItem>(menu.Items[1]);
            Assert.Equal(FontWeights.SemiBold, lazyParent.FontWeight);
            MenuItem loadingPlaceholder = Assert.IsAssignableFrom<MenuItem>(Assert.Single(lazyParent.Items));
            Assert.Equal(FontWeights.Normal, loadingPlaceholder.FontWeight);

            lazyParent.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, lazyParent));
            MenuItem lazyNormalChild = Assert.IsAssignableFrom<MenuItem>(lazyParent.Items[0]);
            MenuItem lazyBoldChild = Assert.IsAssignableFrom<MenuItem>(lazyParent.Items[1]);
            Assert.Equal(FontWeights.Normal, lazyNormalChild.FontWeight);
            Assert.Equal(FontWeights.SemiBold, lazyBoldChild.FontWeight);

            MenuItem lazyEmptyParent = Assert.IsAssignableFrom<MenuItem>(menu.Items[2]);
            Assert.Equal(FontWeights.SemiBold, lazyEmptyParent.FontWeight);
            lazyEmptyParent.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, lazyEmptyParent));
            MenuItem emptyPlaceholder = Assert.IsAssignableFrom<MenuItem>(Assert.Single(lazyEmptyParent.Items));
            Assert.Equal(FontWeights.Normal, emptyPlaceholder.FontWeight);
        });
    }
}

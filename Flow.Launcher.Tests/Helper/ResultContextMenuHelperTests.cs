using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Flow.Launcher.Helper;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.UI;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Helper;

[Collection(WpfUiCollection.Name)]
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
    public void ReusedContextMenu_OpensAtExpectedRelativePositionsAcrossRepeatedOpens()
    {
        StaThreadHelper.Run(() =>
        {
            Border childContainer = new() { Width = 280, Height = 52, Margin = new Thickness(10, 60, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            Border target = new() { Width = 300, Height = 200, Child = childContainer };
            Window window = new()
            {
                Width = 400,
                Height = 300,
                Left = 200,
                Top = 150,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Content = target
            };

            ContextMenu menu = new() { MinWidth = 140 };
            menu.BeginInit();
            menu.EndInit();
            PopupHelper.SetUseSystemBackdrop(menu, true);

            try
            {
                window.Show();
                PumpDispatcher();

                Point OpenAt(UIElement placementTarget, double offsetX, double offsetY)
                {
                    ResultContextMenuHelper.PopulateItems(
                        menu.Items,
                        [new ContextMenuItem { Header = $"Item {offsetX},{offsetY}" }],
                        static _ => { });

                    menu.PlacementTarget = placementTarget;
                    menu.Placement = PlacementMode.Relative;
                    menu.HorizontalOffset = offsetX;
                    menu.VerticalOffset = offsetY;
                    menu.IsOpen = true;
                    PumpDispatcher();

                    Point actualScreenPos = menu.PointToScreen(new Point(0, 0));
                    menu.IsOpen = false;
                    PumpDispatcher();
                    return actualScreenPos;
                }

                // Right-click 1
                Point expected1 = target.PointToScreen(new Point(40, 50));
                Point actual1 = OpenAt(target, 40, 50);

                // Right-click 2 (different position on same target)
                Point expected2 = target.PointToScreen(new Point(150, 100));
                Point actual2 = OpenAt(target, 150, 100);

                // Keyboard open (horizontally centered on child container accounting for menu width, vertically at midpoint)
                ResultContextMenuHelper.PopulateItems(
                    menu.Items,
                    [new ContextMenuItem { Header = "Keyboard Centered Item" }],
                    static _ => { });
                menu.PlacementTarget = childContainer;
                menu.Placement = PlacementMode.Custom;
                menu.CustomPopupPlacementCallback = ResultContextMenuHelper.CenterOnTargetPlacement;
                menu.HorizontalOffset = 0;
                menu.VerticalOffset = 0;
                menu.IsOpen = true;
                PumpDispatcher();

                Point actual3 = menu.PointToScreen(new Point(0, 0));
                double expectedCenteredX = childContainer.PointToScreen(
                    new Point((childContainer.ActualWidth - menu.ActualWidth) / 2, 0)).X;
                double expectedCenteredY = childContainer.PointToScreen(
                    new Point(0, childContainer.ActualHeight / 2)).Y;
                menu.IsOpen = false;
                menu.CustomPopupPlacementCallback = null;
                PumpDispatcher();

                // Right-click 3 (back to list target)
                Point expected4 = target.PointToScreen(new Point(80, 120));
                Point actual4 = OpenAt(target, 80, 120);

                Assert.InRange(Math.Abs(actual1.X - expected1.X), 0, 20);
                Assert.InRange(Math.Abs(actual1.Y - expected1.Y), 0, 20);
                Assert.InRange(Math.Abs(actual2.X - expected2.X), 0, 20);
                Assert.InRange(Math.Abs(actual2.Y - expected2.Y), 0, 20);
                Assert.InRange(Math.Abs(actual3.X - expectedCenteredX), 0, 20);
                Assert.InRange(Math.Abs(actual3.Y - expectedCenteredY), 0, 20);
                Assert.InRange(Math.Abs(actual4.X - expected4.X), 0, 20);
                Assert.InRange(Math.Abs(actual4.Y - expected4.Y), 0, 20);
            }
            finally
            {
                menu.IsOpen = false;
                window.Close();
                PumpDispatcher();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
    }

    [Fact]
    public void PopulateItems_SupportsLazySubItemsIsBoldAndIsChecked()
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
                    IsChecked = true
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
            Assert.True(openItem.IsChecked);

            MenuItem sendToItem = Assert.IsAssignableFrom<MenuItem>(menu.Items[1]);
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
    public void LazySubmenu_OpenedInKeyboardMode_FocusesFirstEnabledItemOnFirstLoad()
    {
        StaThreadHelper.Run(() =>
        {
            Window window = new()
            {
                Width = 300,
                Height = 200,
                Left = 100,
                Top = 100,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false
            };

            ContextMenu menu = new();
            ResultContextMenuHelper.SetShowKeyboardFocusVisual(menu, true);

            ResultContextMenuHelper.PopulateItems(
                menu.Items,
                [
                    new ContextMenuItem
                    {
                        Header = "NanaZip",
                        LazySubItems = static () =>
                        [
                            new ContextMenuItem { Header = "Disabled First", IsEnabled = false },
                            new ContextMenuItem { Header = "Add to archive..." },
                            new ContextMenuItem { Header = "CRC-32" }
                        ]
                    }
                ],
                static _ => { });

            try
            {
                window.Show();
                menu.PlacementTarget = window;
                menu.IsOpen = true;
                PumpDispatcher();

                MenuItem parent = Assert.IsAssignableFrom<MenuItem>(Assert.Single(menu.Items));
                parent.Focus();
                parent.IsSubmenuOpen = true;
                PumpDispatcher();

                Assert.Equal(3, parent.Items.Count);
                MenuItem firstEnabled = Assert.IsAssignableFrom<MenuItem>(parent.Items[1]);
                Assert.True(firstEnabled.IsKeyboardFocused);

                // Synthetic MouseEnter on a sibling while keyboard mode is active must not steal focus
                MenuItem sibling = Assert.IsAssignableFrom<MenuItem>(parent.Items[2]);
                sibling.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
                Assert.True(firstEnabled.IsKeyboardFocused);
                Assert.False(sibling.IsKeyboardFocused);

                // Once mouse mode resumes (ShowKeyboardFocusVisual = false), moving the mouse selects the sibling
                ResultContextMenuHelper.SetShowKeyboardFocusVisual(menu, false);
                sibling.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent });
                Assert.True(sibling.IsKeyboardFocused);
            }
            finally
            {
                menu.IsOpen = false;
                window.Close();
                PumpDispatcher();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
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
    public void PopulateItems_AndInvokeFocusedItem_SupportCheckableStaysOpenOnClickItems()
    {
        StaThreadHelper.Run(() =>
        {
            Window window = new()
            {
                Width = 300,
                Height = 200,
                Left = 100,
                Top = 100,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false
            };

            ContextMenu menu = new();
            int invocations = 0;

            ResultContextMenuHelper.PopulateItems(
                menu.Items,
                [
                    new ContextMenuItem
                    {
                        Header = "Show Properties",
                        IsCheckable = true,
                        IsChecked = true,
                        StaysOpenOnClick = true
                    },
                    new ContextMenuItem
                    {
                        Header = "Close Menu"
                    }
                ],
                _ => invocations++);

            MenuItem toggleItem = Assert.IsAssignableFrom<MenuItem>(menu.Items[0]);
            MenuItem normalItem = Assert.IsAssignableFrom<MenuItem>(menu.Items[1]);
            Assert.True(toggleItem.IsCheckable);
            Assert.True(toggleItem.IsChecked);
            Assert.True(toggleItem.StaysOpenOnClick);
            Assert.False(normalItem.IsCheckable);
            Assert.False(normalItem.StaysOpenOnClick);

            try
            {
                window.Show();
                menu.PlacementTarget = window;
                menu.IsOpen = true;
                PumpDispatcher();

                toggleItem.Focus();
                Assert.True(ResultContextMenuHelper.InvokeFocusedItem(menu, menu));
                Assert.False(toggleItem.IsChecked);
                Assert.True(menu.IsOpen);
                Assert.Equal(1, invocations);

                Assert.True(ResultContextMenuHelper.InvokeFocusedItem(menu, menu));
                Assert.True(toggleItem.IsChecked);
                Assert.True(menu.IsOpen);
                Assert.Equal(2, invocations);

                normalItem.Focus();
                Assert.True(ResultContextMenuHelper.InvokeFocusedItem(menu, menu));
                Assert.False(menu.IsOpen);
                Assert.Equal(3, invocations);
            }
            finally
            {
                menu.IsOpen = false;
                window.Close();
                PumpDispatcher();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
    }

    private static void PumpDispatcher()
    {
        DispatcherFrame frame = new();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new DispatcherOperationCallback(_ =>
            {
                frame.Continue = false;
                return null;
            }),
            null);
        Dispatcher.PushFrame(frame);
    }
}

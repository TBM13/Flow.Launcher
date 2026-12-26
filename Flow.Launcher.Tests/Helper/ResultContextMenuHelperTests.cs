using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Flow.Launcher.Helper;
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
            MenuItem first = Assert.IsType<MenuItem>(menu.Items[0]);
            MenuItem second = Assert.IsType<MenuItem>(menu.Items[1]);
            Assert.IsType<Separator>(menu.Items[2]);
            MenuItem parent = Assert.IsType<MenuItem>(menu.Items[3]);

            Assert.Equal("Run as administrator", first.Header);
            Assert.Equal("Elevate", first.ToolTip);
            Assert.Equal(PlacementMode.Right, ToolTipService.GetPlacement(first));
            Assert.Equal(hotkeyInfo.Hotkey.ToDisplayString(), first.InputGestureText);
            Assert.Equal("Ctrl+C", second.InputGestureText);
            FontIcon firstIcon = Assert.IsType<FontIcon>(first.Icon);
            Assert.Equal("\uE7EF", firstIcon.Glyph);

            MenuItem subItem = Assert.IsType<MenuItem>(Assert.Single(parent.Items));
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

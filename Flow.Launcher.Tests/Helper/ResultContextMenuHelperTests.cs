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

            Assert.Equal(3, menu.Items.Count);
            MenuItem first = Assert.IsType<MenuItem>(menu.Items[0]);
            Assert.IsType<Separator>(menu.Items[1]);
            MenuItem parent = Assert.IsType<MenuItem>(menu.Items[2]);

            Assert.Equal("Run as administrator", first.Header);
            Assert.Equal("Elevate", first.ToolTip);
            Assert.Equal(PlacementMode.Right, ToolTipService.GetPlacement(first));
            Assert.Equal(hotkeyInfo.Hotkey.ToDisplayString(), first.InputGestureText);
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

                // Keyboard open (center of child item container)
                Point expected3 = childContainer.PointToScreen(new Point(childContainer.ActualWidth / 2, childContainer.ActualHeight / 2));
                Point actual3 = OpenAt(childContainer, childContainer.ActualWidth / 2, childContainer.ActualHeight / 2);

                // Right-click 3 (back to list target)
                Point expected4 = target.PointToScreen(new Point(80, 120));
                Point actual4 = OpenAt(target, 80, 120);

                Assert.InRange(Math.Abs(actual1.X - expected1.X), 0, 20);
                Assert.InRange(Math.Abs(actual1.Y - expected1.Y), 0, 20);
                Assert.InRange(Math.Abs(actual2.X - expected2.X), 0, 20);
                Assert.InRange(Math.Abs(actual2.Y - expected2.Y), 0, 20);
                Assert.InRange(Math.Abs(actual3.X - expected3.X), 0, 20);
                Assert.InRange(Math.Abs(actual3.Y - expected3.Y), 0, 20);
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

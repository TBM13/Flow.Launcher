using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Hotkeys;
using Flow.Launcher.PluginSDK.UI;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Helper;

[Collection(WpfUiCollection.Name)]
public class FlowNavigationHelperTests
{
    private static NavigationHotkeyResolver CreateResolver(Dictionary<Key, NavigationAction> extraNoModifierKeys)
    {
        return (Hotkey pressed, out NavigationAction action, out bool isFixed) =>
        {
            if (NavigationHotkeys.TryMatchPrimary(pressed, out action))
            {
                isFixed = true;
                return true;
            }

            if (pressed.Modifiers == ModifierKeys.None && extraNoModifierKeys.TryGetValue(pressed.MainKey, out action))
            {
                isFixed = false;
                return true;
            }

            action = default;
            isFixed = false;
            return false;
        };
    }

    private static KeyEventArgs CreateKeyDownArgs(PresentationSource source, Key key, object? originalSource = null)
    {
        KeyEventArgs args = new(Keyboard.PrimaryDevice, source, timestamp: 0, key)
        {
            RoutedEvent = UIElement.PreviewKeyDownEvent,
            Source = originalSource
        };
        return args;
    }

    [Fact]
    public void ContextMenu_NavigationSupportsExtraKeysSubmenuCollapseEdgeJumpAndCommands()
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

            int commandExecutions = 0;
            ContextMenu menu = new();
            MenuItem firstItem = new() { Header = "First", Command = new RelayCommand(() => commandExecutions++) };
            MenuItem disabledItem = new() { Header = "Disabled", IsEnabled = false };
            MenuItem subChild = new() { Header = "Sub Child" };
            MenuItem parentItem = new() { Header = "More" };
            parentItem.Items.Add(subChild);
            MenuItem lastItem = new() { Header = "Last" };

            menu.Items.Add(firstItem);
            menu.Items.Add(disabledItem);
            menu.Items.Add(parentItem);
            menu.Items.Add(lastItem);

            NavigationHotkeyResolver resolver = CreateResolver(new Dictionary<Key, NavigationAction>
            {
                [Key.F6] = NavigationAction.SelectNext,
                [Key.F7] = NavigationAction.SelectPrevious,
                [Key.F8] = NavigationAction.SelectLast,
                [Key.F9] = NavigationAction.SelectFirst,
                [Key.F10] = NavigationAction.OpenContextMenu,
                [Key.F11] = NavigationAction.CloseContextMenu,
                [Key.F12] = NavigationAction.Confirm
            });

            try
            {
                window.Show();
                menu.PlacementTarget = window;
                menu.IsOpen = true;
                PumpDispatcher();

                PresentationSource source = PresentationSource.FromVisual(menu)!;
                firstItem.Focus();
                Assert.True(firstItem.IsKeyboardFocused);

                // Extra Next skips disabled item and focuses parentItem
                KeyEventArgs nextArgs = CreateKeyDownArgs(source, Key.F6);
                Assert.True(FlowNavigationHelper.HandleContextMenuPreviewKeyDown(menu, nextArgs, resolver));
                Assert.True(nextArgs.Handled);
                Assert.True(parentItem.IsKeyboardFocused);

                // Extra OpenContextMenu expands submenu and focuses subChild
                ResultContextMenuHelper.SetShowKeyboardFocusVisual(menu, true);
                KeyEventArgs expandArgs = CreateKeyDownArgs(source, Key.F10);
                Assert.True(FlowNavigationHelper.HandleContextMenuPreviewKeyDown(menu, expandArgs, resolver));
                PumpDispatcher();
                Assert.True(parentItem.IsSubmenuOpen);
                Assert.True(subChild.IsKeyboardFocused);

                // Extra CloseContextMenu inside submenu closes ONLY the submenu, keeping root menu open
                KeyEventArgs collapseSubArgs = CreateKeyDownArgs(source, Key.F11);
                Assert.True(FlowNavigationHelper.HandleContextMenuPreviewKeyDown(menu, collapseSubArgs, resolver));
                Assert.False(parentItem.IsSubmenuOpen);
                Assert.True(menu.IsOpen);
                Assert.True(parentItem.IsKeyboardFocused);

                // Extra Last jumps to lastItem; Extra First jumps back to firstItem
                Assert.True(FlowNavigationHelper.HandleContextMenuPreviewKeyDown(menu, CreateKeyDownArgs(source, Key.F8), resolver));
                Assert.True(lastItem.IsKeyboardFocused);

                Assert.True(FlowNavigationHelper.HandleContextMenuPreviewKeyDown(menu, CreateKeyDownArgs(source, Key.F9), resolver));
                Assert.True(firstItem.IsKeyboardFocused);

                // Extra Confirm invokes Command-backed MenuItem and closes menu
                Assert.True(FlowNavigationHelper.HandleContextMenuPreviewKeyDown(menu, CreateKeyDownArgs(source, Key.F12), resolver));
                Assert.Equal(1, commandExecutions);
                Assert.False(menu.IsOpen);

                // Reopen menu, expand submenu, and verify Cancel (Esc) closes the entire menu (not just the submenu)
                menu.IsOpen = true;
                PumpDispatcher();
                parentItem.Focus();
                Assert.True(FlowNavigationHelper.HandleContextMenuPreviewKeyDown(menu, CreateKeyDownArgs(source, Key.F10), resolver));
                PumpDispatcher();
                Assert.True(parentItem.IsSubmenuOpen);
                Assert.True(subChild.IsKeyboardFocused);

                KeyEventArgs cancelArgs = CreateKeyDownArgs(source, Key.Escape);
                Assert.True(FlowNavigationHelper.HandleContextMenuPreviewKeyDown(menu, cancelArgs, resolver));
                Assert.True(cancelArgs.Handled);
                Assert.False(menu.IsOpen);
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
    public void ComboBox_OpenDropdownSupportsNavigationConfirmCancelAndTypeAhead()
    {
        StaThreadHelper.Run(() =>
        {
            ComboBox comboBox = new()
            {
                ItemsSource = new[] { "Alpha", "Beta", "Charlie", "Delta", "Echo", "Foxtrot" },
                SelectedIndex = 0
            };

            Window window = new()
            {
                Width = 300,
                Height = 200,
                Left = 100,
                Top = 100,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Content = comboBox
            };

            NavigationHotkeyResolver resolver = CreateResolver(new Dictionary<Key, NavigationAction>
            {
                [Key.F6] = NavigationAction.SelectNext,
                [Key.F7] = NavigationAction.SelectPrevious,
                [Key.F8] = NavigationAction.SelectLast,
                [Key.F9] = NavigationAction.SelectFirst,
                [Key.F11] = NavigationAction.CloseContextMenu,
                [Key.F12] = NavigationAction.Confirm
            });

            try
            {
                window.Show();
                comboBox.Focus();
                comboBox.IsDropDownOpen = true;
                PumpDispatcher();

                PresentationSource source = PresentationSource.FromVisual(comboBox)!;

                // Extra Next moves highlight from Alpha -> Beta, Extra Confirm commits Beta and closes dropdown
                Assert.True(FlowNavigationHelper.HandleComboBoxPreviewKeyDown(comboBox, CreateKeyDownArgs(source, Key.F6), resolver));
                Assert.True(FlowNavigationHelper.HandleComboBoxPreviewKeyDown(comboBox, CreateKeyDownArgs(source, Key.F12), resolver));
                Assert.False(comboBox.IsDropDownOpen);
                Assert.Equal("Beta", comboBox.SelectedItem);

                // Reopen dropdown, jump to Last (Foxtrot), then CloseContextMenu cancels without changing selection
                comboBox.IsDropDownOpen = true;
                PumpDispatcher();
                Assert.True(FlowNavigationHelper.HandleComboBoxPreviewKeyDown(comboBox, CreateKeyDownArgs(source, Key.F8), resolver));
                Assert.True(FlowNavigationHelper.HandleComboBoxPreviewKeyDown(comboBox, CreateKeyDownArgs(source, Key.F11), resolver));
                Assert.False(comboBox.IsDropDownOpen);
                Assert.Equal("Beta", comboBox.SelectedItem);

                // Reopen dropdown and test incremental prefix type-ahead
                comboBox.IsDropDownOpen = true;
                PumpDispatcher();
                PrefixTypeAhead typeAhead = new(timeoutMs: 1000);
                ComboBoxItem? match = FlowNavigationHelper.HandleComboBoxTypeAheadText(comboBox, "de", typeAhead, nowMs: 100);
                Assert.NotNull(match);
                Assert.Equal("Delta", match.Content);
            }
            finally
            {
                comboBox.IsDropDownOpen = false;
                window.Close();
                PumpDispatcher();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
    }

    [Fact]
    public void ListBox_SupportsExtraNavigationHotkeysWhilePreservingBuiltInsAndTextInputs()
    {
        StaThreadHelper.Run(() =>
        {
            ListBox listBox = new()
            {
                ItemsSource = new[] { "One", "Two", "Three", "Four", "Five", "Six", "Seven" },
                SelectedIndex = 0
            };

            Window window = new()
            {
                Width = 300,
                Height = 200,
                Left = 100,
                Top = 100,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Content = listBox
            };

            NavigationHotkeyResolver resolver = CreateResolver(new Dictionary<Key, NavigationAction>
            {
                [Key.F6] = NavigationAction.SelectNext,
                [Key.F7] = NavigationAction.SelectPrevious,
                [Key.F8] = NavigationAction.SelectLast,
                [Key.F9] = NavigationAction.SelectFirst,
                [Key.F10] = NavigationAction.SelectNextPage
            });

            try
            {
                window.Show();
                PumpDispatcher();
                PresentationSource source = PresentationSource.FromVisual(listBox)!;

                // Built-in Down is left to WPF native ListBox handling
                KeyEventArgs nativeDown = CreateKeyDownArgs(source, Key.Down, listBox);
                Assert.False(FlowNavigationHelper.HandleListBoxPreviewKeyDown(listBox, nativeDown, resolver));

                // Extra Next advances and wraps; Extra Previous wraps back
                Assert.True(FlowNavigationHelper.HandleListBoxPreviewKeyDown(listBox, CreateKeyDownArgs(source, Key.F6, listBox), resolver));
                Assert.Equal(1, listBox.SelectedIndex);

                Assert.True(FlowNavigationHelper.HandleListBoxPreviewKeyDown(listBox, CreateKeyDownArgs(source, Key.F8, listBox), resolver));
                Assert.Equal(6, listBox.SelectedIndex);

                Assert.True(FlowNavigationHelper.HandleListBoxPreviewKeyDown(listBox, CreateKeyDownArgs(source, Key.F6, listBox), resolver));
                Assert.Equal(0, listBox.SelectedIndex);

                Assert.True(FlowNavigationHelper.HandleListBoxPreviewKeyDown(listBox, CreateKeyDownArgs(source, Key.F7, listBox), resolver));
                Assert.Equal(6, listBox.SelectedIndex);

                Assert.True(FlowNavigationHelper.HandleListBoxPreviewKeyDown(listBox, CreateKeyDownArgs(source, Key.F9, listBox), resolver));
                Assert.Equal(0, listBox.SelectedIndex);

                Assert.True(FlowNavigationHelper.HandleListBoxPreviewKeyDown(listBox, CreateKeyDownArgs(source, Key.F10, listBox), resolver));
                Assert.Equal(5, listBox.SelectedIndex);

                // Keys originating inside a nested TextBox are ignored
                TextBox nestedTextBox = new();
                Assert.False(FlowNavigationHelper.HandleListBoxPreviewKeyDown(listBox, CreateKeyDownArgs(source, Key.F6, nestedTextBox), resolver));
                Assert.Equal(5, listBox.SelectedIndex);
            }
            finally
            {
                window.Close();
                PumpDispatcher();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
    }

    [Fact]
    public void GlobalClassHandlers_RouteExtraNavigationAcrossContextMenuComboBoxAndListBox()
    {
        StaThreadHelper.Run(() =>
        {
            NavigationHotkeyResolver resolver = CreateResolver(new Dictionary<Key, NavigationAction>
            {
                [Key.F6] = NavigationAction.SelectNext,
                [Key.F11] = NavigationAction.CloseContextMenu,
                [Key.F12] = NavigationAction.Confirm
            });

            FlowNavigationHelper.Initialize(resolver);

            ComboBox comboBox = new()
            {
                ItemsSource = new[] { "First", "Second", "Third" },
                SelectedIndex = 0
            };
            ListBox listBox = new()
            {
                ItemsSource = new[] { "Item 1", "Item 2", "Item 3" },
                SelectedIndex = 0
            };
            StackPanel panel = new();
            panel.Children.Add(comboBox);
            panel.Children.Add(listBox);

            Window window = new()
            {
                Width = 300,
                Height = 200,
                Left = 100,
                Top = 100,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Content = panel
            };

            ContextMenu menu = new();
            MenuItem menuItem1 = new() { Header = "One" };
            MenuItem menuItem2 = new() { Header = "Two" };
            menu.Items.Add(menuItem1);
            menu.Items.Add(menuItem2);

            try
            {
                window.Show();
                PumpDispatcher();
                PresentationSource windowSource = PresentationSource.FromVisual(window)!;

                // ListBox reacts automatically via registered class handler
                listBox.RaiseEvent(CreateKeyDownArgs(windowSource, Key.F6, listBox));
                Assert.Equal(1, listBox.SelectedIndex);

                // ComboBox reacts automatically when dropdown is open
                comboBox.Focus();
                comboBox.IsDropDownOpen = true;
                PumpDispatcher();
                comboBox.RaiseEvent(CreateKeyDownArgs(windowSource, Key.F6, comboBox));
                comboBox.RaiseEvent(CreateKeyDownArgs(windowSource, Key.F12, comboBox));
                Assert.False(comboBox.IsDropDownOpen);
                Assert.Equal("Second", comboBox.SelectedItem);

                // ContextMenu opens in keyboard focus mode and reacts automatically via class handlers
                FlowNavigationHelper.SetOpenedViaKeyboard(menu, true);
                menu.PlacementTarget = window;
                menu.IsOpen = true;
                PumpDispatcher();

                Assert.True(ResultContextMenuHelper.GetShowKeyboardFocusVisual(menu));
                Assert.True(menuItem1.IsKeyboardFocused);

                PresentationSource menuSource = PresentationSource.FromVisual(menu)!;
                menu.RaiseEvent(CreateKeyDownArgs(menuSource, Key.F6, menuItem1));
                Assert.True(menuItem2.IsKeyboardFocused);

                menu.RaiseEvent(CreateKeyDownArgs(menuSource, Key.F11, menuItem2));
                Assert.False(menu.IsOpen);
            }
            finally
            {
                menu.IsOpen = false;
                comboBox.IsDropDownOpen = false;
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

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.PluginSDK.UI;

/// <summary>
/// Provides incremental prefix type-ahead matching with Explorer-style single-character cycling
/// for menus, dropdowns, and lists.
/// </summary>
public sealed class PrefixTypeAhead(long timeoutMs = 1000)
{
    private const CompareOptions PrefixCompareOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    private string _buffer = string.Empty;
    private long _lastInputMs;
    private object? _lastOwner;

    public bool IsActive => _buffer.Length > 0;

    public void Reset()
    {
        _buffer = string.Empty;
        _lastInputMs = 0;
        _lastOwner = null;
    }

    public T? HandleText<T>(
        object owner,
        IReadOnlyList<T> items,
        int focusedIndex,
        Func<T, string> getDisplayText,
        string text,
        long? nowMs = null)
        where T : class
    {
        if (string.IsNullOrEmpty(text) || char.IsControl(text[0]))
            return null;

        long now = nowMs ?? Environment.TickCount64;
        bool expired = _buffer.Length == 0
            || !ReferenceEquals(_lastOwner, owner)
            || (now - _lastInputMs) > timeoutMs;

        // Ignore leading space when starting a fresh search so Space behaves normally when not mid-word
        if (expired && string.IsNullOrWhiteSpace(text))
            return null;

        if (items.Count == 0)
            return null;

        CompareInfo compareInfo = CultureInfo.CurrentCulture.CompareInfo;
        string candidateBuffer = expired ? text : _buffer + text;

        T? match = FindFirstPrefixMatch(items, candidateBuffer, startIndex: 0, getDisplayText, compareInfo);
        if (match is not null)
        {
            _buffer = candidateBuffer;
            _lastInputMs = now;
            _lastOwner = owner;
            return match;
        }

        // Classic Explorer cycling: repeating the same single character (e.g. 'c', 'c') when nothing
        // starts with "cc" cycles to the next item starting with 'c'.
        if (!expired
            && _buffer.Length == 1
            && text.Length == 1
            && compareInfo.Compare(_buffer, text, PrefixCompareOptions) == 0)
        {
            int nextStart = focusedIndex >= 0 ? (focusedIndex + 1) % items.Count : 0;
            T? cycled = FindFirstPrefixMatch(items, _buffer, nextStart, getDisplayText, compareInfo);
            _lastInputMs = now;
            _lastOwner = owner;
            return cycled;
        }

        // Keep timestamp fresh even when no item matched the extended prefix
        _buffer = candidateBuffer;
        _lastInputMs = now;
        _lastOwner = owner;
        return null;
    }

    private static T? FindFirstPrefixMatch<T>(
        IReadOnlyList<T> items,
        string prefix,
        int startIndex,
        Func<T, string> getDisplayText,
        CompareInfo compareInfo)
        where T : class
    {
        int count = items.Count;
        for (int offset = 0; offset < count; offset++)
        {
            T candidate = items[(startIndex + offset) % count];
            string displayText = getDisplayText(candidate);
            if (compareInfo.IsPrefix(displayText, prefix, PrefixCompareOptions))
                return candidate;
        }

        return null;
    }
}

/// <summary>
/// Registers app-wide navigation, type-ahead, and keyboard focus behaviors across all
/// <see cref="ContextMenu"/>, <see cref="ComboBox"/>, and <see cref="ListBox"/> controls.
/// </summary>
public static class FlowNavigationHelper
{
    public const int DefaultPageSize = 5;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(FlowNavigationHelper),
            new PropertyMetadata(true));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    public static readonly DependencyProperty OpenedViaKeyboardProperty =
        DependencyProperty.RegisterAttached(
            "OpenedViaKeyboard",
            typeof(bool),
            typeof(FlowNavigationHelper),
            new PropertyMetadata(false));

    public static bool GetOpenedViaKeyboard(DependencyObject obj) => (bool)obj.GetValue(OpenedViaKeyboardProperty);

    public static void SetOpenedViaKeyboard(DependencyObject obj, bool value) => obj.SetValue(OpenedViaKeyboardProperty, value);

    private sealed class ContextMenuNavState
    {
        public PrefixTypeAhead TypeAhead { get; } = new();
        public (int X, int Y)? KeyboardCursorPos { get; set; }
    }

    private sealed class ComboBoxNavState
    {
        public PrefixTypeAhead TypeAhead { get; } = new();
        public bool Subscribed { get; set; }
    }

    private static readonly ConditionalWeakTable<ContextMenu, ContextMenuNavState> s_contextMenuStates = [];
    private static readonly ConditionalWeakTable<ComboBox, ComboBoxNavState> s_comboBoxStates = [];

    private static bool s_classHandlersRegistered;
    private static NavigationHotkeyResolver s_resolver = DefaultResolveNavigation;
    private static Func<(int X, int Y)?>? s_tryGetCursorPosition;

    private static bool DefaultResolveNavigation(Hotkey pressed, out NavigationAction action, out bool isFixed)
    {
        isFixed = NavigationHotkeys.TryMatchPrimary(pressed, out action);
        return isFixed;
    }

    /// <summary>
    /// Initializes app-wide navigation handlers for <see cref="ContextMenu"/>, <see cref="ComboBox"/>,
    /// and <see cref="ListBox"/> controls.
    /// </summary>
    public static void Initialize(
        NavigationHotkeyResolver resolver,
        Func<(int X, int Y)?>? tryGetCursorPosition = null)
    {
        s_resolver = resolver;
        s_tryGetCursorPosition = tryGetCursorPosition;

        if (s_classHandlersRegistered)
            return;

        s_classHandlersRegistered = true;

        // ContextMenu class handlers
        EventManager.RegisterClassHandler(
            typeof(ContextMenu),
            ContextMenu.OpenedEvent,
            new RoutedEventHandler(OnContextMenuOpened));
        EventManager.RegisterClassHandler(
            typeof(ContextMenu),
            ContextMenu.ClosedEvent,
            new RoutedEventHandler(OnContextMenuClosed));
        EventManager.RegisterClassHandler(
            typeof(ContextMenu),
            UIElement.PreviewKeyDownEvent,
            new KeyEventHandler(OnContextMenuPreviewKeyDown));
        EventManager.RegisterClassHandler(
            typeof(ContextMenu),
            UIElement.PreviewTextInputEvent,
            new TextCompositionEventHandler(OnContextMenuPreviewTextInput));
        EventManager.RegisterClassHandler(
            typeof(ContextMenu),
            UIElement.PreviewMouseMoveEvent,
            new MouseEventHandler(OnContextMenuPreviewMouseMove));

        // ComboBox class handlers
        EventManager.RegisterClassHandler(
            typeof(ComboBox),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnComboBoxLoaded));
        EventManager.RegisterClassHandler(
            typeof(ComboBox),
            FrameworkElement.UnloadedEvent,
            new RoutedEventHandler(OnComboBoxUnloaded));
        EventManager.RegisterClassHandler(
            typeof(ComboBox),
            UIElement.PreviewKeyDownEvent,
            new KeyEventHandler(OnComboBoxPreviewKeyDown));
        EventManager.RegisterClassHandler(
            typeof(ComboBox),
            UIElement.PreviewTextInputEvent,
            new TextCompositionEventHandler(OnComboBoxPreviewTextInput));

        // ListBox class handler
        EventManager.RegisterClassHandler(
            typeof(ListBox),
            UIElement.PreviewKeyDownEvent,
            new KeyEventHandler(OnListBoxPreviewKeyDown));
    }

    #region ContextMenu

    private static void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || !GetIsEnabled(menu))
            return;

        ContextMenuNavState state = s_contextMenuStates.GetOrCreateValue(menu);
        state.TypeAhead.Reset();

        bool openedViaKeyboard = GetOpenedViaKeyboard(menu)
            || ResultContextMenuHelper.GetShowKeyboardFocusVisual(menu)
            || InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        SetOpenedViaKeyboard(menu, false);

        ApplyMenuItemFocusVisualStyle(menu);

        if (openedViaKeyboard)
        {
            SetContextMenuKeyboardFocusMode(menu, state, enabled: true);
            ResultContextMenuHelper.FocusFirstEnabledItem(menu);
        }
        else
        {
            SetContextMenuKeyboardFocusMode(menu, state, enabled: false);
        }
    }

    private static void OnContextMenuClosed(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu)
            return;

        SetOpenedViaKeyboard(menu, false);
        ResultContextMenuHelper.SetShowKeyboardFocusVisual(menu, false);

        if (s_contextMenuStates.TryGetValue(menu, out ContextMenuNavState? state))
        {
            state.TypeAhead.Reset();
            state.KeyboardCursorPos = null;
        }
    }

    private static void OnContextMenuPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || sender is not ContextMenu menu || !GetIsEnabled(menu))
            return;

        ContextMenuNavState state = s_contextMenuStates.GetOrCreateValue(menu);
        HandleContextMenuPreviewKeyDown(menu, e, s_resolver, state);
    }

    private static void OnContextMenuPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (e.Handled || sender is not ContextMenu menu || !GetIsEnabled(menu))
            return;

        ContextMenuNavState state = s_contextMenuStates.GetOrCreateValue(menu);
        HandleContextMenuPreviewTextInput(menu, e, state);
    }

    private static void OnContextMenuPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not ContextMenu menu || !GetIsEnabled(menu))
            return;

        if (!ResultContextMenuHelper.GetShowKeyboardFocusVisual(menu))
            return;

        ContextMenuNavState state = s_contextMenuStates.GetOrCreateValue(menu);
        if (GetCursorPosition(menu, e) is not { } cur)
            return;

        if (state.KeyboardCursorPos is not { } prev)
        {
            state.KeyboardCursorPos = cur;
            return;
        }

        if (prev.X == cur.X && prev.Y == cur.Y)
            return;

        state.TypeAhead.Reset();
        SetContextMenuKeyboardFocusMode(menu, state, enabled: false);
    }

    private static void SetContextMenuKeyboardFocusMode(ContextMenu menu, ContextMenuNavState state, bool enabled)
    {
        ResultContextMenuHelper.SetShowKeyboardFocusVisual(menu, enabled);
        state.KeyboardCursorPos = enabled ? GetCursorPosition(menu, mouseEvent: null) : null;
    }

    private static (int X, int Y)? GetCursorPosition(UIElement element, MouseEventArgs? mouseEvent)
    {
        if (s_tryGetCursorPosition?.Invoke() is { } physical)
            return physical;

        if (PresentationSource.FromVisual(element) is not null)
        {
            try
            {
                Point local = mouseEvent is not null ? mouseEvent.GetPosition(element) : Mouse.GetPosition(element);
                Point screen = element.PointToScreen(local);
                return ((int)Math.Round(screen.X), (int)Math.Round(screen.Y));
            }
            catch (InvalidOperationException)
            {
            }
        }

        return null;
    }

    private static void ApplyMenuItemFocusVisualStyle(ItemsControl menu)
    {
        foreach (object item in menu.Items)
        {
            MenuItem? menuItem = item as MenuItem
                ?? menu.ItemContainerGenerator.ContainerFromItem(item) as MenuItem;

            if (menuItem is null)
                continue;

            if (!ReferenceEquals(menuItem.FocusVisualStyle, ResultContextMenuHelper.MenuItemFocusVisualStyle))
                menuItem.FocusVisualStyle = ResultContextMenuHelper.MenuItemFocusVisualStyle;

            if (menuItem.HasItems)
                ApplyMenuItemFocusVisualStyle(menuItem);
        }
    }

    /// <summary>
    /// Handles navigation hotkeys inside an open <see cref="ContextMenu"/>.
    /// </summary>
    public static bool HandleContextMenuPreviewKeyDown(
        ContextMenu menu,
        KeyEventArgs e,
        NavigationHotkeyResolver resolver)
        => HandleContextMenuPreviewKeyDown(menu, e, resolver, state: null);

    private static bool HandleContextMenuPreviewKeyDown(
        ContextMenu menu,
        KeyEventArgs e,
        NavigationHotkeyResolver resolver,
        ContextMenuNavState? state)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed || key.IsModifierKey())
            return false;

        if (state is not null)
            SetContextMenuKeyboardFocusMode(menu, state, enabled: true);

        // While mid-word in type-ahead (e.g. "open i"), prevent Space from triggering MenuItem actions
        if (key == Key.Space && state is { TypeAhead.IsActive: true })
        {
            ItemsControl typeAheadMenu = ResultContextMenuHelper.GetActiveMenu(menu);
            if (HandleMenuTypeAheadText(typeAheadMenu, " ", state.TypeAhead) is { } spaceMatch)
                FocusMenuItem(spaceMatch);
            e.Handled = true;
            return true;
        }

        if (key is Key.Tab or Key.Back)
            state?.TypeAhead.Reset();

        Hotkey pressed = new(key, Keyboard.Modifiers);
        if (!resolver(pressed, out NavigationAction action, out bool isFixed))
            return false;

        state?.TypeAhead.Reset();
        ItemsControl activeMenu = ResultContextMenuHelper.GetActiveMenu(menu);
        bool isInSubmenu = !ReferenceEquals(activeMenu, menu);

        switch (action)
        {
            case NavigationAction.CloseContextMenu:
                if (isInSubmenu && activeMenu is MenuItem parentMenuItem)
                {
                    parentMenuItem.IsSubmenuOpen = false;
                    parentMenuItem.Focus();
                }
                else
                {
                    menu.IsOpen = false;
                }
                e.Handled = true;
                return true;

            case NavigationAction.Cancel:
                menu.IsOpen = false;
                e.Handled = true;
                return true;

            case NavigationAction.SelectNext:
                ResultContextMenuHelper.MoveFocus(activeMenu, +1);
                e.Handled = true;
                return true;

            case NavigationAction.SelectPrevious:
                ResultContextMenuHelper.MoveFocus(activeMenu, -1);
                e.Handled = true;
                return true;

            case NavigationAction.SelectNextPage:
                ResultContextMenuHelper.MoveFocusByPage(activeMenu, +1, DefaultPageSize);
                e.Handled = true;
                return true;

            case NavigationAction.SelectPreviousPage:
                ResultContextMenuHelper.MoveFocusByPage(activeMenu, -1, DefaultPageSize);
                e.Handled = true;
                return true;

            case NavigationAction.SelectFirst:
                ResultContextMenuHelper.FocusEdgeItem(activeMenu, first: true);
                e.Handled = true;
                return true;

            case NavigationAction.SelectLast:
                ResultContextMenuHelper.FocusEdgeItem(activeMenu, first: false);
                e.Handled = true;
                return true;

            case NavigationAction.OpenContextMenu:
            case NavigationAction.OpenExtendedContextMenu:
                if (ResultContextMenuHelper.GetFocusedEnabledItem(activeMenu) is { HasItems: true } submenuHeader)
                {
                    submenuHeader.IsSubmenuOpen = true;
                    ResultContextMenuHelper.ScheduleSubmenuInitialFocus(submenuHeader);
                    e.Handled = true;
                    return true;
                }

                if (!isFixed)
                {
                    e.Handled = true;
                    return true;
                }

                return false;

            case NavigationAction.Confirm:
                if (isFixed)
                    return false;

                ResultContextMenuHelper.InvokeFocusedItem(activeMenu, menu);
                e.Handled = true;
                return true;

            default:
                return false;
        }
    }

    private static bool HandleContextMenuPreviewTextInput(
        ContextMenu menu,
        TextCompositionEventArgs e,
        ContextMenuNavState state)
    {
        if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]))
            return false;

        // Space is already handled in PreviewKeyDown when mid-word; ignore standalone Space here
        if (e.Text == " ")
            return false;

        SetContextMenuKeyboardFocusMode(menu, state, enabled: true);

        ItemsControl activeMenu = ResultContextMenuHelper.GetActiveMenu(menu);
        if (HandleMenuTypeAheadText(activeMenu, e.Text, state.TypeAhead) is { } match)
            FocusMenuItem(match);

        e.Handled = true;
        return true;
    }

    public static MenuItem? HandleMenuTypeAheadText(
        ItemsControl activeMenu,
        string text,
        PrefixTypeAhead typeAhead,
        long? nowMs = null)
    {
        List<MenuItem> enabledItems = ResultContextMenuHelper.GetEnabledItems(activeMenu, out int focusedIndex);
        return typeAhead.HandleText(
            activeMenu,
            enabledItems,
            focusedIndex,
            ResultContextMenuHelper.GetMenuItemDisplayText,
            text,
            nowMs);
    }

    private static void FocusMenuItem(MenuItem item)
    {
        item.BringIntoView();
        item.Focus();
    }

    #endregion

    #region ComboBox

    private static void OnComboBoxLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ComboBox comboBox)
            return;

        ComboBoxNavState state = s_comboBoxStates.GetOrCreateValue(comboBox);
        if (state.Subscribed)
            return;

        state.Subscribed = true;
        comboBox.DropDownOpened += OnComboBoxDropDownOpened;
        comboBox.DropDownClosed += OnComboBoxDropDownClosed;
    }

    private static void OnComboBoxUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ComboBox comboBox || !s_comboBoxStates.TryGetValue(comboBox, out ComboBoxNavState? state))
            return;

        if (!state.Subscribed)
            return;

        state.Subscribed = false;
        comboBox.DropDownOpened -= OnComboBoxDropDownOpened;
        comboBox.DropDownClosed -= OnComboBoxDropDownClosed;
        state.TypeAhead.Reset();
    }

    private static void OnComboBoxDropDownOpened(object? sender, EventArgs e)
    {
        if (sender is ComboBox comboBox && s_comboBoxStates.TryGetValue(comboBox, out ComboBoxNavState? state))
            state.TypeAhead.Reset();
    }

    private static void OnComboBoxDropDownClosed(object? sender, EventArgs e)
    {
        if (sender is ComboBox comboBox && s_comboBoxStates.TryGetValue(comboBox, out ComboBoxNavState? state))
            state.TypeAhead.Reset();
    }

    private static void OnComboBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || sender is not ComboBox comboBox || !GetIsEnabled(comboBox))
            return;

        ComboBoxNavState state = s_comboBoxStates.GetOrCreateValue(comboBox);
        HandleComboBoxPreviewKeyDown(comboBox, e, s_resolver, state.TypeAhead);
    }

    private static void OnComboBoxPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (e.Handled || sender is not ComboBox comboBox || !GetIsEnabled(comboBox))
            return;

        if (!comboBox.IsDropDownOpen || comboBox.IsEditable)
            return;

        ComboBoxNavState state = s_comboBoxStates.GetOrCreateValue(comboBox);
        HandleComboBoxPreviewTextInput(comboBox, e, state.TypeAhead);
    }

    /// <summary>
    /// Handles navigation hotkeys inside an open <see cref="ComboBox"/> dropdown.
    /// </summary>
    public static bool HandleComboBoxPreviewKeyDown(
        ComboBox comboBox,
        KeyEventArgs e,
        NavigationHotkeyResolver resolver,
        PrefixTypeAhead? typeAhead = null)
    {
        if (!comboBox.IsDropDownOpen)
            return false;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed || key.IsModifierKey())
            return false;

        if (key == Key.Space && typeAhead is { IsActive: true } && !comboBox.IsEditable)
        {
            if (HandleComboBoxTypeAheadText(comboBox, " ", typeAhead) is { } spaceMatch)
                FocusComboBoxItem(comboBox, spaceMatch);
            e.Handled = true;
            return true;
        }

        if (key is Key.Tab or Key.Back)
            typeAhead?.Reset();

        Hotkey pressed = new(key, Keyboard.Modifiers);
        if (!resolver(pressed, out NavigationAction action, out bool isFixed))
            return false;

        // Don't hijack navigation keys used for inline editing inside editable ComboBoxes
        if (comboBox.IsEditable && isFixed && action is NavigationAction.OpenContextMenu or NavigationAction.CloseContextMenu or NavigationAction.SelectFirst or NavigationAction.SelectLast)
            return false;

        typeAhead?.Reset();

        switch (action)
        {
            case NavigationAction.SelectNext:
                MoveComboBoxFocus(comboBox, delta: +1, wrap: true);
                e.Handled = true;
                return true;

            case NavigationAction.SelectPrevious:
                MoveComboBoxFocus(comboBox, delta: -1, wrap: true);
                e.Handled = true;
                return true;

            case NavigationAction.SelectNextPage:
                MoveComboBoxFocus(comboBox, delta: +DefaultPageSize, wrap: false);
                e.Handled = true;
                return true;

            case NavigationAction.SelectPreviousPage:
                MoveComboBoxFocus(comboBox, delta: -DefaultPageSize, wrap: false);
                e.Handled = true;
                return true;

            case NavigationAction.SelectFirst:
                FocusComboBoxEdge(comboBox, first: true);
                e.Handled = true;
                return true;

            case NavigationAction.SelectLast:
                FocusComboBoxEdge(comboBox, first: false);
                e.Handled = true;
                return true;

            case NavigationAction.Confirm:
                CommitHighlightedComboBoxItem(comboBox);
                e.Handled = true;
                return true;

            case NavigationAction.Cancel:
            case NavigationAction.CloseContextMenu:
                comboBox.IsDropDownOpen = false;
                comboBox.Focus();
                e.Handled = true;
                return true;

            case NavigationAction.OpenContextMenu:
            case NavigationAction.OpenExtendedContextMenu:
                if (!isFixed)
                {
                    e.Handled = true;
                    return true;
                }
                return false;

            default:
                return false;
        }
    }

    internal static bool HandleComboBoxPreviewTextInput(
        ComboBox comboBox,
        TextCompositionEventArgs e,
        PrefixTypeAhead typeAhead)
    {
        if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]) || e.Text == " ")
            return false;

        if (HandleComboBoxTypeAheadText(comboBox, e.Text, typeAhead) is { } match)
            FocusComboBoxItem(comboBox, match);

        e.Handled = true;
        return true;
    }

    public static ComboBoxItem? HandleComboBoxTypeAheadText(
        ComboBox comboBox,
        string text,
        PrefixTypeAhead typeAhead,
        long? nowMs = null)
    {
        List<ComboBoxItem> enabledItems = GetEnabledComboBoxItems(comboBox, out int focusedIndex);
        return typeAhead.HandleText(
            comboBox,
            enabledItems,
            focusedIndex,
            item => GetComboBoxItemDisplayText(comboBox, item),
            text,
            nowMs);
    }

    private static List<ComboBoxItem> GetEnabledComboBoxItems(ComboBox comboBox, out int focusedIndex)
    {
        List<ComboBoxItem> enabledItems = [];
        focusedIndex = -1;
        int selectedFallbackIndex = -1;

        for (int i = 0; i < comboBox.Items.Count; i++)
        {
            ComboBoxItem? container = comboBox.Items[i] as ComboBoxItem
                ?? comboBox.ItemContainerGenerator.ContainerFromIndex(i) as ComboBoxItem;

            if (container is not { IsEnabled: true })
                continue;

            if (container.IsKeyboardFocused || container.IsHighlighted)
                focusedIndex = enabledItems.Count;
            else if (container.IsSelected && selectedFallbackIndex < 0)
                selectedFallbackIndex = enabledItems.Count;

            enabledItems.Add(container);
        }

        if (focusedIndex < 0)
            focusedIndex = selectedFallbackIndex;

        return enabledItems;
    }

    private static bool MoveComboBoxFocus(ComboBox comboBox, int delta, bool wrap)
    {
        List<ComboBoxItem> enabledItems = GetEnabledComboBoxItems(comboBox, out int focusedIndex);
        if (enabledItems.Count == 0)
            return false;

        int nextIndex;
        if (focusedIndex < 0)
        {
            nextIndex = delta >= 0 ? 0 : enabledItems.Count - 1;
        }
        else if (wrap)
        {
            nextIndex = ((focusedIndex + delta) % enabledItems.Count + enabledItems.Count) % enabledItems.Count;
        }
        else
        {
            nextIndex = Math.Clamp(focusedIndex + delta, 0, enabledItems.Count - 1);
        }

        FocusComboBoxItem(comboBox, enabledItems[nextIndex]);
        return true;
    }

    private static bool FocusComboBoxEdge(ComboBox comboBox, bool first)
    {
        List<ComboBoxItem> enabledItems = GetEnabledComboBoxItems(comboBox, out _);
        if (enabledItems.Count == 0)
            return false;

        FocusComboBoxItem(comboBox, first ? enabledItems[0] : enabledItems[^1]);
        return true;
    }

    private static void FocusComboBoxItem(ComboBox comboBox, ComboBoxItem item)
    {
        item.BringIntoView();
        item.Focus();
    }

    private static void CommitHighlightedComboBoxItem(ComboBox comboBox)
    {
        List<ComboBoxItem> enabledItems = GetEnabledComboBoxItems(comboBox, out int focusedIndex);
        if (focusedIndex >= 0 && focusedIndex < enabledItems.Count)
        {
            ComboBoxItem target = enabledItems[focusedIndex];
            object? dataItem = comboBox.ItemContainerGenerator.ItemFromContainer(target);
            if (!ReferenceEquals(dataItem, DependencyProperty.UnsetValue))
                comboBox.SelectedItem = dataItem;
            else
                target.IsSelected = true;
        }

        comboBox.IsDropDownOpen = false;
        comboBox.Focus();
    }

    private static string GetComboBoxItemDisplayText(ComboBox comboBox, ComboBoxItem container)
    {
        object? dataItem = comboBox.ItemContainerGenerator.ItemFromContainer(container);
        if (ReferenceEquals(dataItem, DependencyProperty.UnsetValue))
            dataItem = container.Content;

        if (dataItem is null)
            return string.Empty;

        if (!string.IsNullOrEmpty(comboBox.DisplayMemberPath))
        {
            object? propValue = dataItem.GetType().GetProperty(comboBox.DisplayMemberPath)?.GetValue(dataItem);
            if (propValue is not null)
                return propValue.ToString() ?? string.Empty;
        }

        if (dataItem is ContentControl contentControl && contentControl.Content is not null)
            return contentControl.Content.ToString() ?? string.Empty;

        return dataItem.ToString() ?? string.Empty;
    }

    #endregion

    #region ListBox

    private static void OnListBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || sender is not ListBox listBox || !GetIsEnabled(listBox))
            return;

        HandleListBoxPreviewKeyDown(listBox, e, s_resolver);
    }

    /// <summary>
    /// Handles extra (user-configured) navigation hotkeys inside any focused <see cref="ListBox"/>,
    /// leaving built-in keys to WPF's native <see cref="ListBox"/> keyboard handling.
    /// </summary>
    public static bool HandleListBoxPreviewKeyDown(
        ListBox listBox,
        KeyEventArgs e,
        NavigationHotkeyResolver resolver)
    {
        if (listBox.Items.Count == 0)
            return false;

        if (IsInsideTextInputOrPopup(e.OriginalSource as DependencyObject, listBox))
            return false;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed || key.IsModifierKey())
            return false;

        Hotkey pressed = new(key, Keyboard.Modifiers);
        if (!resolver(pressed, out NavigationAction action, out bool isFixed) || isFixed)
            return false;

        switch (action)
        {
            case NavigationAction.SelectNext:
                MoveListBoxSelection(listBox, delta: +1, wrap: true);
                e.Handled = true;
                return true;

            case NavigationAction.SelectPrevious:
                MoveListBoxSelection(listBox, delta: -1, wrap: true);
                e.Handled = true;
                return true;

            case NavigationAction.SelectNextPage:
                MoveListBoxSelection(listBox, delta: +DefaultPageSize, wrap: false);
                e.Handled = true;
                return true;

            case NavigationAction.SelectPreviousPage:
                MoveListBoxSelection(listBox, delta: -DefaultPageSize, wrap: false);
                e.Handled = true;
                return true;

            case NavigationAction.SelectFirst:
                SelectListBoxEdge(listBox, first: true);
                e.Handled = true;
                return true;

            case NavigationAction.SelectLast:
                SelectListBoxEdge(listBox, first: false);
                e.Handled = true;
                return true;

            default:
                return false;
        }
    }

    private static bool IsInsideTextInputOrPopup(DependencyObject? source, ListBox stopAt)
    {
        DependencyObject? current = source;
        while (current is not null && !ReferenceEquals(current, stopAt))
        {
            if (current is TextBoxBase or PasswordBox or ComboBox or ContextMenu)
                return true;

            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private static List<int> GetEnabledListBoxIndices(ListBox listBox, out int currentEnabledPos)
    {
        List<int> indices = new(listBox.Items.Count);
        currentEnabledPos = -1;
        int selectedIndex = listBox.SelectedIndex;

        for (int i = 0; i < listBox.Items.Count; i++)
        {
            if (listBox.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem { IsEnabled: false })
                continue;

            if (i == selectedIndex)
                currentEnabledPos = indices.Count;

            indices.Add(i);
        }

        return indices;
    }

    private static void MoveListBoxSelection(ListBox listBox, int delta, bool wrap)
    {
        List<int> enabled = GetEnabledListBoxIndices(listBox, out int currentPos);
        if (enabled.Count == 0)
            return;

        int nextPos;
        if (currentPos < 0)
        {
            nextPos = delta >= 0 ? 0 : enabled.Count - 1;
        }
        else if (wrap)
        {
            nextPos = ((currentPos + delta) % enabled.Count + enabled.Count) % enabled.Count;
        }
        else
        {
            nextPos = Math.Clamp(currentPos + delta, 0, enabled.Count - 1);
        }

        SelectAndFocusListBoxIndex(listBox, enabled[nextPos]);
    }

    private static void SelectListBoxEdge(ListBox listBox, bool first)
    {
        List<int> enabled = GetEnabledListBoxIndices(listBox, out _);
        if (enabled.Count == 0)
            return;

        SelectAndFocusListBoxIndex(listBox, first ? enabled[0] : enabled[^1]);
    }

    private static void SelectAndFocusListBoxIndex(ListBox listBox, int index)
    {
        listBox.SelectedIndex = index;
        object item = listBox.Items[index];
        listBox.ScrollIntoView(item);

        if (listBox.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem container)
            container.Focus();
    }

    #endregion
}

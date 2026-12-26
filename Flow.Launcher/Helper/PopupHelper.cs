using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Flow.Launcher.Interop;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.PluginSDK.UI;

namespace Flow.Launcher.Helper;

/// <summary>
/// Attached properties for enabling Windows 11 rounded corners and Acrylic backdrop blur on WPF <see cref="Popup"/> and <see cref="ContextMenu"/> controls.
/// </summary>
public static class PopupHelper
{
    private static readonly MethodInfo? s_hookupParentPopup = typeof(ContextMenu).GetMethod(
        "HookupParentPopup",
        BindingFlags.Instance | BindingFlags.NonPublic);
    public static readonly DependencyProperty UseSystemBackdropProperty = DependencyProperty.RegisterAttached(
        "UseSystemBackdrop",
        typeof(bool),
        typeof(PopupHelper),
        new PropertyMetadata(false, OnUseSystemBackdropChanged));

    public static bool GetUseSystemBackdrop(DependencyObject obj) => (bool)obj.GetValue(UseSystemBackdropProperty);

    public static void SetUseSystemBackdrop(DependencyObject obj, bool value) => obj.SetValue(UseSystemBackdropProperty, value);

    private static void OnUseSystemBackdropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (!WindowHelper.SupportsAcrylicPopup)
            return;

        if (d is Popup popup)
        {
            popup.Initialized -= OnPopupInitialized;
            popup.Loaded -= OnPopupLoaded;
            popup.Unloaded -= OnPopupUnloaded;
            popup.Opened -= OnPopupOpened;
            if (popup.Child is not null)
                PresentationSource.RemoveSourceChangedHandler(popup.Child, OnChildSourceChanged);

            if ((bool)e.NewValue)
            {
                if (popup.Child is ToolTip)
                    return;

                popup.Initialized += OnPopupInitialized;
                popup.Loaded += OnPopupLoaded;
                popup.Unloaded += OnPopupUnloaded;
                popup.Opened += OnPopupOpened;

                ConfigurePopup(popup);
            }
        }
        else if (d is ContextMenu menu)
        {
            menu.Initialized -= OnContextMenuInitialized;
            menu.Opened -= OnContextMenuOpened;
            PresentationSource.RemoveSourceChangedHandler(menu, OnChildSourceChanged);

            if ((bool)e.NewValue)
            {
                menu.Initialized += OnContextMenuInitialized;
                menu.Opened += OnContextMenuOpened;
                PresentationSource.AddSourceChangedHandler(menu, OnChildSourceChanged);

                // HookupParentPopup mutates logical Parent and would trigger a cyclic Style error if run mid-UpdateStyleProperty.
                if (menu.IsInitialized)
                    menu.Dispatcher.BeginInvoke(DispatcherPriority.Send, () => EnsureNonLayeredContextMenuPopup(menu));
            }
        }
    }

    private static void OnContextMenuInitialized(object? sender, EventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            menu.Initialized -= OnContextMenuInitialized;
            EnsureNonLayeredContextMenuPopup(menu);
        }
    }

    private static void EnsureNonLayeredContextMenuPopup(ContextMenu menu)
    {
        if (!GetUseSystemBackdrop(menu) || menu.IsOpen)
            return;

        // ContextMenu forces WS_EX_LAYERED on its internal Popup, letting alpha=0 pixels pass mouse hover to underlying windows.
        if (menu.Parent is null)
            s_hookupParentPopup?.Invoke(menu, null);

        if (menu.Parent is Popup popup && popup.AllowsTransparency && !popup.IsOpen)
            popup.AllowsTransparency = false;
    }

    private static void OnPopupInitialized(object? sender, EventArgs e)
    {
        if (sender is Popup popup)
        {
            popup.Initialized -= OnPopupInitialized;
            if (popup.Child is ToolTip)
            {
                popup.Loaded -= OnPopupLoaded;
                popup.Unloaded -= OnPopupUnloaded;
                popup.Opened -= OnPopupOpened;
                return;
            }

            ConfigurePopup(popup);
        }
    }

    private static void OnPopupLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Popup popup)
            ConfigurePopup(popup);
    }

    private static void ConfigurePopup(Popup popup)
    {
        // ToolTip manages its own layered/hit-test-transparent popup window; forcing
        // AllowsTransparency=false and DWM backdrop breaks rapid tooltip switches and mouse pass-through.
        if (popup.Child is null or ToolTip)
            return;

        if (!popup.IsOpen && popup.AllowsTransparency)
            popup.AllowsTransparency = false;

        if (FindPopupChromeBorder(popup.Child) is { } border)
        {
            bool hadSubmenuMargin = border.Margin != default;
            border.Background = Brushes.Transparent;
            border.BorderThickness = new Thickness(0);
            border.CornerRadius = new CornerRadius(0);
            border.Margin = new Thickness(0);
            border.Effect = null;

            // WPF Fluent MenuItem anchors PART_Popup to the inset MenuItemContent grid with a negative
            // VerticalOffset sized for SubmenuBorder's drop-shadow Margin. Re-anchor to the full MenuItem
            // once the shadow margin is removed so submenus open cleanly beside the parent menu and stay
            // above any visible auto-hide taskbar.
            if (hadSubmenuMargin && popup.TemplatedParent is MenuItem parentMenuItem)
            {
                double topPaddingDip = border.Padding.Top;
                popup.PlacementTarget = parentMenuItem;
                popup.Placement = PlacementMode.Custom;
                popup.HorizontalOffset = 0;
                popup.VerticalOffset = 0;
                popup.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
                {
                    if (!parentMenuItem.IsLoaded || PresentationSource.FromVisual(parentMenuItem) is null)
                        return [new CustomPopupPlacement(new Point(targetSize.Width, -topPaddingDip), PopupPrimaryAxis.Vertical)];

                    DpiScale dpi = VisualTreeHelper.GetDpi(parentMenuItem);
                    Point parentOrigin = parentMenuItem.PointToScreen(new Point(0, 0));
                    Rect usableArea = TaskbarHelper.GetUsableMonitorBoundsPhysical(parentOrigin);
                    return ResultContextMenuHelper.PlaceSubmenuInArea(
                        popupSize,
                        targetSize,
                        parentOrigin,
                        verticalOffset: -topPaddingDip * dpi.DpiScaleY,
                        usableArea);
                };
            }
        }

        PresentationSource.RemoveSourceChangedHandler(popup.Child, OnChildSourceChanged);
        PresentationSource.AddSourceChangedHandler(popup.Child, OnChildSourceChanged);
    }

    private static Border? FindPopupChromeBorder(UIElement child)
    {
        if (child is Border directBorder)
            return directBorder;

        // WPF Fluent MenuItem submenus wrap SubmenuBorder inside a single-child Grid.
        if (child is Panel { Children.Count: 1 } panel && panel.Children[0] is Border panelBorder)
            return panelBorder;

        if (child is Decorator { Child: Border decoratorBorder })
            return decoratorBorder;

        return null;
    }

    private static void OnPopupUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Popup popup && popup.Child is not null)
            PresentationSource.RemoveSourceChangedHandler(popup.Child, OnChildSourceChanged);
    }

    private static void OnChildSourceChanged(object? sender, SourceChangedEventArgs e)
    {
        if (e.NewSource is HwndSource hs && sender is DependencyObject element and not ToolTip)
            ApplyBackdrop(hs, IsDarkTheme(element));
    }

    private static void OnPopupOpened(object? sender, EventArgs e)
    {
        if (sender is Popup popup && popup.Child is not null and not ToolTip && PresentationSource.FromVisual(popup.Child) is HwndSource hs)
        {
            ApplyBackdrop(hs, IsDarkTheme(popup));

            if (popup.TemplatedParent is MenuItem parentMenuItem)
            {
                PlaceSubmenuBehindParent(popup, parentMenuItem);
                popup.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    if (popup.IsOpen)
                        PlaceSubmenuBehindParent(popup, parentMenuItem);
                });
            }
        }
    }

    private static void PlaceSubmenuBehindParent(Popup submenuPopup, MenuItem parentMenuItem)
    {
        if (submenuPopup.Child is null
            || PresentationSource.FromVisual(submenuPopup.Child) is not HwndSource subSource
            || PresentationSource.FromVisual(parentMenuItem) is not HwndSource parentSource)
        {
            return;
        }

        WindowHelper.PlaceBehindIfDisjoint(subSource.Handle, parentSource.Handle);
    }

    private static void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu && PresentationSource.FromVisual(menu) is HwndSource hs)
            ApplyBackdrop(hs, IsDarkTheme(menu));
    }

    private static void ApplyBackdrop(HwndSource source, bool isDark)
    {
        if (source.Handle == 0)
            return;

        source.CompositionTarget.BackgroundColor = Colors.Transparent;
        WindowHelper.EnablePopupAcrylic(source.Handle, isDark);
    }

    private static bool IsDarkTheme(DependencyObject element)
    {
        object? brush = element is FrameworkElement fe
            ? fe.TryFindResource("TextFillColorPrimaryBrush")
            : Application.Current?.TryFindResource("TextFillColorPrimaryBrush");

        return brush is SolidColorBrush solid && (solid.Color.R + solid.Color.G + solid.Color.B) > 384;
    }
}

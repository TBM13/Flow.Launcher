using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using CommunityToolkit.Mvvm.DependencyInjection;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.ViewModel;

namespace Flow.Launcher.Controls;

public partial class ResultListBox
{
    private readonly ToolTip _resultToolTip = new();
    private FrameworkElement? _activeToolTipOwner;
    private Point _lastpos, _dragStart;
    private Result? _dragResult;
    private bool _mouseDownOnResult;
    private ResultViewModel? _rightMouseDownResult;

    public ScrollViewer? ScrollViewer { get; private set; }

    public Func<bool>? IsContextMenuOpen { get; set; }

    public event Action? ResultLeftClicked;
    public event Action<ResultViewModel, Point, Point>? ResultRightClicked;

    public ResultListBox()
    {
        InitializeComponent();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        ScrollViewer = (ScrollViewer)GetTemplateChild("ListBoxScrollViewer");
    }

    public ListBoxItem? GetContainerForItem(ResultViewModel item)
    {
        ScrollIntoView(item);
        if (ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container)
            return container;

        UpdateLayout();
        return ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;
    }

    public void SyncStationaryMousePosition()
    {
        _lastpos = Mouse.GetPosition(this);
    }

    public void CloseActiveToolTip()
    {
        if (_resultToolTip.IsOpen)
            _resultToolTip.IsOpen = false;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[0] != null)
            ScrollIntoView(e.AddedItems[0]);
    }

    private void OnMouseEnter(object sender, MouseEventArgs e)
    {
        _lastpos = e.GetPosition(this);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (ShellContextMenu.IsContextMenuOpen || IsContextMenuOpen?.Invoke() == true)
            return;

        Point p = e.GetPosition(this);
        if (_lastpos != p && sender is ListBoxItem item)
        {
            if (!item.IsSelected)
                item.IsSelected = true;

            _lastpos = p;
        }
    }

    private void OnResultToolTipOpening(object sender, ToolTipEventArgs e)
    {
        // WPF tooltips use a topmost popup window. Don't let a result tooltip
        // overtake an open context menu.
        if (ShellContextMenu.IsContextMenuOpen || IsContextMenuOpen?.Invoke() == true)
        {
            CloseActiveToolTip();
            e.Handled = true;
            return;
        }

        if (sender is FrameworkElement { DataContext: ResultViewModel vm } element)
        {
            if (_activeToolTipOwner is not null && !ReferenceEquals(_activeToolTipOwner, element))
            {
                _resultToolTip.IsOpen = false;
                _activeToolTipOwner.ToolTip = string.Empty;
            }

            _activeToolTipOwner = element;
            _resultToolTip.Content = vm.ToolTip;
            element.ToolTip = _resultToolTip;
        }
    }

    private void OnItemLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element)
            return;

        // Unsubscribe first to prevent duplicate registrations during UI recycling
        element.DataContextChanged -= OnItemDataContextChanged;
        element.DataContextChanged += OnItemDataContextChanged;
        SetupViewModel(element);
    }

    private void OnItemUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            element.DataContextChanged -= OnItemDataContextChanged;

            if (element.DataContext is ResultViewModel viewModel)
                viewModel.GetScreenCenterPoint = null;
        }
    }

    private void OnItemDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement element)
            return;

        if (e.OldValue is ResultViewModel oldViewModel)
            oldViewModel.GetScreenCenterPoint = null;

        SetupViewModel(element);
    }

    private static void SetupViewModel(FrameworkElement element)
    {
        if (element.DataContext is ResultViewModel viewModel)
        {
            viewModel.GetScreenCenterPoint = () => CalculateScreenCenterPoint(element);
            _ = viewModel.LoadImageAsync();
        }
    }

    private static Point? CalculateScreenCenterPoint(FrameworkElement element)
    {
        if (!element.IsLoaded || PresentationSource.FromVisual(element) is null)
            return null;

        try
        {
            Point centerPoint = new(element.ActualWidth / 2, element.ActualHeight / 2);
            return element.PointToScreen(centerPoint);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private void ResultList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Mouse.DirectlyOver is not FrameworkElement { DataContext: ResultViewModel vm })
        {
            _mouseDownOnResult = false;
            _dragResult = null;
            return;
        }

        _mouseDownOnResult = true;
        _dragResult = vm.Result;
        _dragStart = e.GetPosition(null);
    }

    private void ResultList_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragResult is null)
        {
            _dragStart = default;
            _dragResult = null;
            return;
        }

        Point mousePosition = e.GetPosition(null);
        Vector diff = _dragStart - mousePosition;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        Result result = _dragResult;
        _dragResult = null;

        DataObject? data;
        DragDropEffects effects;
        if (result.CreateDragData is { } createDragData)
        {
            try
            {
                data = createDragData();
            }
            catch (Exception ex)
            {
                Ioc.Default.GetService<Logger<ResultListBox>>()?.LogError(ex, $"Failed to create drag data for result '{result.Title}'");
                return;
            }

            if (data is null)
                return;

            effects = DragDropEffects.Copy;
        }
        else
        {
            string path = result.CopyText;
            if (!Path.Exists(path))
                return;

            data = new DataObject(DataFormats.FileDrop, new[] { path });
            effects = DragDropEffects.Move | DragDropEffects.Copy;
        }

        _mouseDownOnResult = false;
        Ioc.Default.GetService<ILauncherAPI>()?.HideMainWindow();
        try
        {
            DragDrop.DoDragDrop((DependencyObject)sender, data, effects);
        }
        catch (Exception ex)
        {
            Ioc.Default.GetService<Logger<ResultListBox>>()?.LogError(ex, $"Drag-and-drop failed for result '{result.Title}'");
        }
    }

    private void ResultListBox_OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Suppress built-in descendant context menus (such as ScrollBar's default scroll menu)
        e.Handled = true;
    }

    private void ResultListBox_OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        ResultViewModel? vm = FindResultViewModel(e.OriginalSource as DependencyObject);
        _rightMouseDownResult = vm;
        if (vm is not null)
            SelectedItem = vm;

        e.Handled = true;
    }

    private void ResultListBox_OnPreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        ResultViewModel? downResult = _rightMouseDownResult;
        _rightMouseDownResult = null;
        e.Handled = true;

        if (downResult is null)
            return;

        ResultViewModel? vm = FindResultViewModel(e.OriginalSource as DependencyObject);
        if (vm is null)
            return;

        SelectedItem = vm;
        Point clickRelativePoint = e.GetPosition(this);
        Point clickScreenPoint = PointToScreen(clickRelativePoint);
        ResultRightClicked?.Invoke(vm, clickRelativePoint, clickScreenPoint);
    }

    private void ResultListBox_OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        bool wasDownOnResult = _mouseDownOnResult;
        _mouseDownOnResult = false;
        _dragResult = null;

        if (wasDownOnResult && FindResultViewModel(e.OriginalSource as DependencyObject) is { } vm)
        {
            SelectedItem = vm;
            ResultLeftClicked?.Invoke();
            e.Handled = true;
        }
    }

    private static ResultViewModel? FindResultViewModel(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ListBoxItem { DataContext: ResultViewModel vm })
                return vm;

            source = source is Visual or Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return null;
    }
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.DependencyInjection;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.ViewModel;

namespace Flow.Launcher.Controls;

public partial class ResultListBox
{
    private Point _lastpos, _dragStart;
    private Result? _dragResult;
    private bool _mouseDownOnResult;

    public ScrollViewer? ScrollViewer { get; private set; }

    public ResultListBox()
    {
        InitializeComponent();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        ScrollViewer = (ScrollViewer)GetTemplateChild("ListBoxScrollViewer");
    }

    public static readonly DependencyProperty RightClickResultCommandProperty =
        DependencyProperty.Register(nameof(RightClickResultCommand), typeof(ICommand), typeof(ResultListBox), new UIPropertyMetadata(null));

    public ICommand RightClickResultCommand
    {
        get => (ICommand)GetValue(RightClickResultCommandProperty);
        set => SetValue(RightClickResultCommandProperty, value);
    }

    public static readonly DependencyProperty LeftClickResultCommandProperty =
        DependencyProperty.Register(nameof(LeftClickResultCommand), typeof(ICommand), typeof(ResultListBox), new UIPropertyMetadata(null));

    public ICommand LeftClickResultCommand
    {
        get => (ICommand)GetValue(LeftClickResultCommandProperty);
        set => SetValue(LeftClickResultCommandProperty, value);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[0] != null)
            ScrollIntoView(e.AddedItems[0]);
    }

    private void OnMouseEnter(object sender, MouseEventArgs e)
    {
        _lastpos = e.GetPosition(null);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        Point p = e.GetPosition(null);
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
        // overtake the native shell menu while its modal message loop is active.
        if (ShellContextMenu.IsContextMenuOpen)
        {
            e.Handled = true;
            return;
        }

        if (sender is FrameworkElement { DataContext: ResultViewModel vm } element)
            element.ToolTip = vm.ToolTip;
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

    private void ResultListBox_OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Mouse.DirectlyOver is FrameworkElement { DataContext: ResultViewModel vm })
        {
            SelectedItem = vm;
            RightClickResultCommand?.Execute(null);
            e.Handled = true;
        }
    }

    private void ResultListBox_OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        bool wasDownOnResult = _mouseDownOnResult;
        _mouseDownOnResult = false;
        _dragResult = null;

        if (wasDownOnResult && Mouse.DirectlyOver is FrameworkElement { DataContext: ResultViewModel vm })
        {
            SelectedItem = vm;
            LeftClickResultCommand?.Execute(null);
            e.Handled = true;
        }
    }
}

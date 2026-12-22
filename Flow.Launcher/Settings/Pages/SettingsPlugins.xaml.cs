using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Flow.Launcher.ViewModel;

namespace Flow.Launcher.Settings.Pages;

public partial class SettingsPlugins
{
    private const double AutoScrollThreshold = 40;
    private const double AutoScrollStep = 18;

    private Point _dragStartPoint;
    private PluginViewModel? _draggedItem;
    private Grid? _draggedRow;
    private Grid? _activeIndicatorRow;
    private bool _insertAfter;

    public SettingsPlugins()
    {
        InitializeComponent();
    }

    private void DragHandle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PluginViewModel item } handle)
            return;

        _dragStartPoint = e.GetPosition(null);
        _draggedItem = item;
        _draggedRow = FindRowGrid(handle);
    }

    private void DragHandle_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ClearPendingDrag();
    }

    private void DragHandle_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggedItem is null || sender is not FrameworkElement handle)
            return;

        Point currentPosition = e.GetPosition(null);
        Vector diff = _dragStartPoint - currentPosition;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        PluginViewModel draggedItem = _draggedItem;
        Grid? draggedRow = _draggedRow;
        if (draggedRow is not null)
            draggedRow.Opacity = 0.5;

        try
        {
            DragDrop.DoDragDrop(handle, new DataObject(typeof(PluginViewModel), draggedItem), DragDropEffects.Move);
        }
        finally
        {
            if (draggedRow is not null)
                draggedRow.Opacity = 1.0;

            ClearDropIndicator();
            ClearPendingDrag();
        }
    }

    private void PluginRow_DragOver(object sender, DragEventArgs e)
    {
        if (sender is not Grid row
            || !e.Data.GetDataPresent(typeof(PluginViewModel))
            || e.Data.GetData(typeof(PluginViewModel)) is not PluginViewModel dragged
            || row.DataContext is not PluginViewModel target)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        e.Effects = DragDropEffects.Move;
        e.Handled = true;

        AutoScrollParent(e);

        if (ReferenceEquals(dragged, target))
        {
            ClearDropIndicator();
            return;
        }

        bool insertAfter = e.GetPosition(row).Y >= row.ActualHeight / 2.0;
        ShowDropIndicator(row, insertAfter);
    }

    private void PluginRow_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is Grid row && ReferenceEquals(row, _activeIndicatorRow))
            ClearDropIndicator();
    }

    private void PluginRow_Drop(object sender, DragEventArgs e)
    {
        bool insertAfter = _insertAfter;
        ClearDropIndicator();

        if (sender is not Grid row
            || DataContext is not SettingsPluginsViewModel vm
            || !e.Data.GetDataPresent(typeof(PluginViewModel))
            || e.Data.GetData(typeof(PluginViewModel)) is not PluginViewModel dragged
            || row.DataContext is not PluginViewModel target
            || ReferenceEquals(dragged, target))
        {
            return;
        }

        int sourceIndex = vm.Plugins.IndexOf(dragged);
        int targetIndex = vm.Plugins.IndexOf(target);
        if (sourceIndex < 0 || targetIndex < 0)
            return;

        int insertIndex = insertAfter ? targetIndex + 1 : targetIndex;
        if (sourceIndex < insertIndex)
            insertIndex--;

        vm.MovePlugin(sourceIndex, insertIndex);
        e.Handled = true;
    }

    private void ShowDropIndicator(Grid row, bool insertAfter)
    {
        if (ReferenceEquals(_activeIndicatorRow, row) && _insertAfter == insertAfter)
            return;

        ClearDropIndicator();
        _activeIndicatorRow = row;
        _insertAfter = insertAfter;

        if (row.FindName(insertAfter ? "BottomDropIndicator" : "TopDropIndicator") is Rectangle indicator)
            indicator.Visibility = Visibility.Visible;
    }

    private void ClearDropIndicator()
    {
        if (_activeIndicatorRow is not null)
        {
            if (_activeIndicatorRow.FindName("TopDropIndicator") is Rectangle top)
                top.Visibility = Visibility.Collapsed;
            if (_activeIndicatorRow.FindName("BottomDropIndicator") is Rectangle bottom)
                bottom.Visibility = Visibility.Collapsed;

            _activeIndicatorRow = null;
        }
    }

    private void ClearPendingDrag()
    {
        _draggedItem = null;
        _draggedRow = null;
    }

    private void AutoScrollParent(DragEventArgs e)
    {
        ScrollViewer? scrollViewer = FindAncestor<ScrollViewer>(this);
        if (scrollViewer is null)
            return;

        double y = e.GetPosition(scrollViewer).Y;
        if (y < AutoScrollThreshold)
            scrollViewer.ScrollToVerticalOffset(Math.Max(0, scrollViewer.VerticalOffset - AutoScrollStep));
        else if (y > scrollViewer.ActualHeight - AutoScrollThreshold)
            scrollViewer.ScrollToVerticalOffset(Math.Min(scrollViewer.ScrollableHeight, scrollViewer.VerticalOffset + AutoScrollStep));
    }

    private static Grid? FindRowGrid(DependencyObject element)
    {
        DependencyObject? current = VisualTreeHelper.GetParent(element);
        while (current is not null)
        {
            if (current is Grid { AllowDrop: true } row)
                return row;

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private static T? FindAncestor<T>(DependencyObject element) where T : DependencyObject
    {
        DependencyObject? current = VisualTreeHelper.GetParent(element);
        while (current is not null)
        {
            if (current is T match)
                return match;

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}

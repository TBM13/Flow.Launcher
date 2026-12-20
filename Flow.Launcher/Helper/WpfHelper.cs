using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Flow.Launcher.Helper;

public static class WpfHelper
{
    public static readonly DependencyProperty DisableMouseWheelSelectionProperty = DependencyProperty.RegisterAttached(
        "DisableMouseWheelSelection",
        typeof(bool),
        typeof(WpfHelper),
        new PropertyMetadata(false, OnDisableMouseWheelSelectionChanged));

    public static bool GetDisableMouseWheelSelection(DependencyObject obj) => (bool)obj.GetValue(DisableMouseWheelSelectionProperty);

    public static void SetDisableMouseWheelSelection(DependencyObject obj, bool value) => obj.SetValue(DisableMouseWheelSelectionProperty, value);

    private static void OnDisableMouseWheelSelectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ComboBox comboBox)
            return;

        comboBox.PreviewMouseWheel -= OnComboBoxPreviewMouseWheel;
        if ((bool)e.NewValue)
            comboBox.PreviewMouseWheel += OnComboBoxPreviewMouseWheel;
    }

    private static void OnComboBoxPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ComboBox comboBox || e.Handled || comboBox.IsDropDownOpen)
            return;

        // Swallow tunneling wheel on closed ComboBox so ComboBox.OnMouseWheel cannot switch selection, then bubble to parent ScrollViewer.
        e.Handled = true;
        SmoothScrollHelper.BubbleMouseWheelToParent(comboBox, e);
    }
}

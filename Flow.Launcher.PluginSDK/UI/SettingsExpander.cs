using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Flow.Launcher.PluginSDK.UI;

[ContentProperty(nameof(Content))]
public class SettingsExpander : ItemsControl
{
    static SettingsExpander()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(SettingsExpander),
            new FrameworkPropertyMetadata(typeof(SettingsExpander)));
    }

    public SettingsExpander()
    {
        Loaded += (_, _) => UpdateIsNested();
    }

    public static readonly RoutedEvent ExpandedEvent = EventManager.RegisterRoutedEvent(
        nameof(Expanded),
        RoutingStrategy.Bubble,
        typeof(RoutedEventHandler),
        typeof(SettingsExpander));

    public event RoutedEventHandler Expanded
    {
        add => AddHandler(ExpandedEvent, value);
        remove => RemoveHandler(ExpandedEvent, value);
    }

    public static readonly RoutedEvent CollapsedEvent = EventManager.RegisterRoutedEvent(
        nameof(Collapsed),
        RoutingStrategy.Bubble,
        typeof(RoutedEventHandler),
        typeof(SettingsExpander));

    public event RoutedEventHandler Collapsed
    {
        add => AddHandler(CollapsedEvent, value);
        remove => RemoveHandler(CollapsedEvent, value);
    }

    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header),
        typeof(string),
        typeof(SettingsExpander),
        new PropertyMetadata(null, OnHeaderChanged));

    public string? Header
    {
        get => (string?)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    private static readonly DependencyPropertyKey HasHeaderPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasHeader),
        typeof(bool),
        typeof(SettingsExpander),
        new PropertyMetadata(false));

    public static readonly DependencyProperty HasHeaderProperty = HasHeaderPropertyKey.DependencyProperty;

    public bool HasHeader => (bool)GetValue(HasHeaderProperty);

    private static void OnHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingsExpander expander)
        {
            expander.SetValue(HasHeaderPropertyKey, !string.IsNullOrEmpty((string?)e.NewValue));
        }
    }

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description),
        typeof(string),
        typeof(SettingsExpander),
        new PropertyMetadata(null, OnDescriptionChanged));

    public string? Description
    {
        get => (string?)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    private static readonly DependencyPropertyKey HasDescriptionPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasDescription),
        typeof(bool),
        typeof(SettingsExpander),
        new PropertyMetadata(false));

    public static readonly DependencyProperty HasDescriptionProperty = HasDescriptionPropertyKey.DependencyProperty;

    public bool HasDescription => (bool)GetValue(HasDescriptionProperty);

    private static void OnDescriptionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingsExpander expander)
        {
            expander.SetValue(HasDescriptionPropertyKey, !string.IsNullOrEmpty((string?)e.NewValue));
        }
    }

    public static readonly DependencyProperty HeaderIconProperty = DependencyProperty.Register(
        nameof(HeaderIcon),
        typeof(object),
        typeof(SettingsExpander),
        new PropertyMetadata(null, OnHeaderIconChanged));

    public object? HeaderIcon
    {
        get => GetValue(HeaderIconProperty);
        set => SetValue(HeaderIconProperty, value);
    }

    private static readonly DependencyPropertyKey HasHeaderIconPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasHeaderIcon),
        typeof(bool),
        typeof(SettingsExpander),
        new PropertyMetadata(false));

    public static readonly DependencyProperty HasHeaderIconProperty = HasHeaderIconPropertyKey.DependencyProperty;

    public bool HasHeaderIcon => (bool)GetValue(HasHeaderIconProperty);

    private static void OnHeaderIconChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingsExpander expander)
        {
            expander.SetValue(HasHeaderIconPropertyKey, e.NewValue is not null);
        }
    }

    public static readonly DependencyProperty ContentProperty = DependencyProperty.Register(
        nameof(Content),
        typeof(object),
        typeof(SettingsExpander),
        new PropertyMetadata(null));

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius),
        typeof(CornerRadius),
        typeof(SettingsExpander),
        new PropertyMetadata(new CornerRadius(5)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public static readonly DependencyProperty IsExpandableProperty = DependencyProperty.Register(
        nameof(IsExpandable),
        typeof(bool),
        typeof(SettingsExpander),
        new PropertyMetadata(true, OnIsExpandableChanged));

    public bool IsExpandable
    {
        get => (bool)GetValue(IsExpandableProperty);
        set => SetValue(IsExpandableProperty, value);
    }

    private static void OnIsExpandableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingsExpander expander)
        {
            if (!(bool)e.NewValue && expander.IsExpanded)
                expander.SetCurrentValue(IsExpandedProperty, false);

            expander.CoerceValue(IsExpandedProperty);
        }
    }

    public static readonly DependencyProperty IsExpandedProperty = DependencyProperty.Register(
        nameof(IsExpanded),
        typeof(bool),
        typeof(SettingsExpander),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnIsExpandedChanged, CoerceIsExpanded));

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    private static object CoerceIsExpanded(DependencyObject d, object baseValue)
        => d is SettingsExpander { IsExpandable: false } ? false : baseValue;

    private static void OnIsExpandedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingsExpander expander)
        {
            bool expanded = (bool)e.NewValue;
            expander.RaiseEvent(new RoutedEventArgs(expanded ? ExpandedEvent : CollapsedEvent, expander));
        }
    }

    private static readonly DependencyPropertyKey IsNestedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsNested),
        typeof(bool),
        typeof(SettingsExpander),
        new PropertyMetadata(false));

    public static readonly DependencyProperty IsNestedProperty = IsNestedPropertyKey.DependencyProperty;

    public bool IsNested => (bool)GetValue(IsNestedProperty);

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        UpdateIsNested();
    }

    private void UpdateIsNested()
    {
        SetValue(IsNestedPropertyKey, SettingsCard.HasSettingsContainerAncestor(this));
    }

    protected override bool IsItemItsOwnContainerOverride(object item)
    {
        return item is FrameworkElement;
    }

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        if (element is SettingsCard card)
        {
            card.CornerRadius = new CornerRadius(0);
            int index = ItemContainerGenerator.IndexFromContainer(element);
            card.BorderThickness = index == 0 ? new Thickness(0) : new Thickness(0, 1, 0, 0);
        }
    }
}

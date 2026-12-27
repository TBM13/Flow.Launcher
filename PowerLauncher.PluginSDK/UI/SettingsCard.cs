using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PowerLauncher.PluginSDK.UI;

public enum SettingsCardContentAlignment
{
    Right,
    Vertical
}

public class SettingsCard : ContentControl
{
    static SettingsCard()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(SettingsCard),
            new FrameworkPropertyMetadata(typeof(SettingsCard)));
    }

    public static readonly RoutedEvent ClickEvent = EventManager.RegisterRoutedEvent(
        nameof(Click),
        RoutingStrategy.Bubble,
        typeof(RoutedEventHandler),
        typeof(SettingsCard));

    public event RoutedEventHandler Click
    {
        add => AddHandler(ClickEvent, value);
        remove => RemoveHandler(ClickEvent, value);
    }

    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header),
        typeof(string),
        typeof(SettingsCard),
        new PropertyMetadata(null, OnHeaderChanged));

    public string? Header
    {
        get => (string?)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    private static readonly DependencyPropertyKey HasHeaderPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasHeader),
        typeof(bool),
        typeof(SettingsCard),
        new PropertyMetadata(false));

    public static readonly DependencyProperty HasHeaderProperty = HasHeaderPropertyKey.DependencyProperty;

    public bool HasHeader => (bool)GetValue(HasHeaderProperty);

    private static void OnHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingsCard card)
        {
            card.SetValue(HasHeaderPropertyKey, !string.IsNullOrEmpty((string?)e.NewValue));
        }
    }

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description),
        typeof(string),
        typeof(SettingsCard),
        new PropertyMetadata(null, OnDescriptionChanged));

    public string? Description
    {
        get => (string?)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    private static readonly DependencyPropertyKey HasDescriptionPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasDescription),
        typeof(bool),
        typeof(SettingsCard),
        new PropertyMetadata(false));

    public static readonly DependencyProperty HasDescriptionProperty = HasDescriptionPropertyKey.DependencyProperty;

    public bool HasDescription => (bool)GetValue(HasDescriptionProperty);

    private static void OnDescriptionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingsCard card)
        {
            card.SetValue(HasDescriptionPropertyKey, !string.IsNullOrEmpty((string?)e.NewValue));
        }
    }

    public static readonly DependencyProperty HeaderIconProperty = DependencyProperty.Register(
        nameof(HeaderIcon),
        typeof(object),
        typeof(SettingsCard),
        new PropertyMetadata(null, OnHeaderIconChanged));

    public object? HeaderIcon
    {
        get => GetValue(HeaderIconProperty);
        set => SetValue(HeaderIconProperty, value);
    }

    private static readonly DependencyPropertyKey HasHeaderIconPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasHeaderIcon),
        typeof(bool),
        typeof(SettingsCard),
        new PropertyMetadata(false));

    public static readonly DependencyProperty HasHeaderIconProperty = HasHeaderIconPropertyKey.DependencyProperty;

    public bool HasHeaderIcon => (bool)GetValue(HasHeaderIconProperty);

    private static void OnHeaderIconChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingsCard card)
        {
            card.SetValue(HasHeaderIconPropertyKey, e.NewValue is not null);
        }
    }

    public static readonly DependencyProperty HeaderBadgeProperty = DependencyProperty.Register(
        nameof(HeaderBadge),
        typeof(object),
        typeof(SettingsCard),
        new PropertyMetadata(null, OnHeaderBadgeChanged));

    public object? HeaderBadge
    {
        get => GetValue(HeaderBadgeProperty);
        set => SetValue(HeaderBadgeProperty, value);
    }

    private static readonly DependencyPropertyKey HasHeaderBadgePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasHeaderBadge),
        typeof(bool),
        typeof(SettingsCard),
        new PropertyMetadata(false));

    public static readonly DependencyProperty HasHeaderBadgeProperty = HasHeaderBadgePropertyKey.DependencyProperty;

    public bool HasHeaderBadge => (bool)GetValue(HasHeaderBadgeProperty);

    private static void OnHeaderBadgeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingsCard card)
        {
            card.SetValue(HasHeaderBadgePropertyKey, e.NewValue is not null);
        }
    }

    public static readonly DependencyProperty ActionIconProperty = DependencyProperty.Register(
        nameof(ActionIcon),
        typeof(object),
        typeof(SettingsCard),
        new PropertyMetadata(null, OnActionIconChanged));

    public object? ActionIcon
    {
        get => GetValue(ActionIconProperty);
        set => SetValue(ActionIconProperty, value);
    }

    private static readonly DependencyPropertyKey HasActionIconPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasActionIcon),
        typeof(bool),
        typeof(SettingsCard),
        new PropertyMetadata(false));

    public static readonly DependencyProperty HasActionIconProperty = HasActionIconPropertyKey.DependencyProperty;

    public bool HasActionIcon => (bool)GetValue(HasActionIconProperty);

    private static void OnActionIconChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingsCard card)
        {
            card.SetValue(HasActionIconPropertyKey, e.NewValue is not null);
        }
    }

    public static readonly DependencyProperty IsClickEnabledProperty = DependencyProperty.Register(
        nameof(IsClickEnabled),
        typeof(bool),
        typeof(SettingsCard),
        new PropertyMetadata(false));

    public bool IsClickEnabled
    {
        get => (bool)GetValue(IsClickEnabledProperty);
        set => SetValue(IsClickEnabledProperty, value);
    }

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command),
        typeof(ICommand),
        typeof(SettingsCard),
        new PropertyMetadata(null));

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(
        nameof(CommandParameter),
        typeof(object),
        typeof(SettingsCard),
        new PropertyMetadata(null));

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    private static readonly DependencyPropertyKey IsPressedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsPressed),
        typeof(bool),
        typeof(SettingsCard),
        new PropertyMetadata(false));

    public static readonly DependencyProperty IsPressedProperty = IsPressedPropertyKey.DependencyProperty;

    public bool IsPressed => (bool)GetValue(IsPressedProperty);

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius),
        typeof(CornerRadius),
        typeof(SettingsCard),
        new PropertyMetadata(new CornerRadius(5)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public static readonly DependencyProperty ContentAlignmentProperty = DependencyProperty.Register(
        nameof(ContentAlignment),
        typeof(SettingsCardContentAlignment),
        typeof(SettingsCard),
        new PropertyMetadata(SettingsCardContentAlignment.Right));

    public SettingsCardContentAlignment ContentAlignment
    {
        get => (SettingsCardContentAlignment)GetValue(ContentAlignmentProperty);
        set => SetValue(ContentAlignmentProperty, value);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);

        if (!IsClickEnabled || e.Handled)
            return;

        Focus();
        CaptureMouse();
        SetValue(IsPressedPropertyKey, true);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);

        if (!IsPressed)
            return;

        bool shouldInvoke = IsClickEnabled
            && IsMouseCaptured
            && new Rect(RenderSize).Contains(e.GetPosition(this));

        if (IsMouseCaptured)
            ReleaseMouseCapture();

        ClearValue(IsPressedPropertyKey);
        e.Handled = true;

        if (shouldInvoke)
            InvokeClick();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);

        if (IsPressed)
            ClearValue(IsPressedPropertyKey);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (!IsClickEnabled || e.Handled || !ReferenceEquals(e.OriginalSource, this))
            return;

        if (e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            InvokeClick();
        }
    }

    private void InvokeClick()
    {
        RaiseEvent(new RoutedEventArgs(ClickEvent, this));

        if (Command is { } command && command.CanExecute(CommandParameter))
            command.Execute(CommandParameter);
    }
}

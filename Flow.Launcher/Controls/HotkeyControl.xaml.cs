using System.ComponentModel;
using System.Windows;
using Flow.Launcher.Dialogs;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.Controls;

public partial class HotkeyControl
{
    private static readonly string[] NoneKeys = ["None"];

    public static readonly DependencyProperty HotkeyInfoProperty = DependencyProperty.Register(
        nameof(HotkeyInfo),
        typeof(HotkeyInfo),
        typeof(HotkeyControl),
        new PropertyMetadata(null, OnHotkeyInfoChanged)
    );

    public HotkeyInfo? HotkeyInfo
    {
        get => (HotkeyInfo?)GetValue(HotkeyInfoProperty);
        set => SetValue(HotkeyInfoProperty, value);
    }

    public static readonly DependencyProperty DisplayHotkeyProperty = DependencyProperty.Register(
        nameof(DisplayHotkey),
        typeof(Hotkey?),
        typeof(HotkeyControl),
        new PropertyMetadata(null, OnDisplayHotkeyChanged)
    );

    public Hotkey? DisplayHotkey
    {
        get => (Hotkey?)GetValue(DisplayHotkeyProperty);
        set => SetValue(DisplayHotkeyProperty, value);
    }

    private HotkeyInfo? _subscribedHotkeyInfo;

    public HotkeyControl()
    {
        InitializeComponent();
        Loaded += (_, _) => SubscribeToCurrentHotkeyInfo();
        Unloaded += (_, _) => UnsubscribeFromHotkeyInfo();
        UpdateUI();
    }

    private static void OnHotkeyInfoChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HotkeyControl control)
        {
            control.UnsubscribeFromHotkeyInfo();
            if (control.IsLoaded)
                control.SubscribeToCurrentHotkeyInfo();
            control.UpdateUI();
        }
    }

    private static void OnDisplayHotkeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HotkeyControl control)
            control.UpdateUI();
    }

    private void SubscribeToCurrentHotkeyInfo()
    {
        if (ReferenceEquals(_subscribedHotkeyInfo, HotkeyInfo))
            return;

        UnsubscribeFromHotkeyInfo();
        _subscribedHotkeyInfo = HotkeyInfo;
        if (_subscribedHotkeyInfo is not null)
            _subscribedHotkeyInfo.PropertyChanged += OnHotkeyPropertyChanged;
    }

    private void UnsubscribeFromHotkeyInfo()
    {
        if (_subscribedHotkeyInfo is not null)
        {
            _subscribedHotkeyInfo.PropertyChanged -= OnHotkeyPropertyChanged;
            _subscribedHotkeyInfo = null;
        }
    }

    private void OnHotkeyPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HotkeyInfo.Hotkey) or "")
        {
            if (Dispatcher.CheckAccess())
                UpdateUI();
            else
                Dispatcher.InvokeAsync(UpdateUI);
        }
    }

    public void GetNewHotkey(object sender, RoutedEventArgs e)
    {
        OpenHotkeyDialog();
    }

    private void OpenHotkeyDialog()
    {
        if (HotkeyInfo is null)
            return;

        HotkeyControlDialog dialog = new(HotkeyInfo)
        {
            Owner = Window.GetWindow(this)
        };

        dialog.ShowDialog();
    }

    private void UpdateUI()
    {
        Hotkey activeHotkey = HotkeyInfo?.Hotkey ?? DisplayHotkey ?? default;
        HotkeyButton.IsEnabled = HotkeyInfo is not null;
        KeysList.ItemsSource = activeHotkey.IsValid
            ? activeHotkey.ToDisplayParts()
            : NoneKeys;
    }
}

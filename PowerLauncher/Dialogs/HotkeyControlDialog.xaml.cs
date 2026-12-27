using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.DependencyInjection;
using PowerLauncher.Core.Hotkeys;
using PowerLauncher.Interop;
using PowerLauncher.PluginSDK.Hotkeys;

namespace PowerLauncher.Dialogs;

public partial class HotkeyControlDialog : Window
{
    private static readonly string[] NoneKeys = ["None"];

    private readonly HotkeyManager _hotkeyManager = Ioc.Default.GetRequiredService<HotkeyManager>();
    private readonly bool _isGlobalHotkey;
    private Hotkey _newHotkey;
    private bool _recordingStopped;

    public string WindowTitle { get; }
    public string InstructionsText { get; }
    public HotkeyInfo Hotkey { get; init; }

    public HotkeyControlDialog(HotkeyInfo hotkey)
    {
        WindowTitle = hotkey.Name;
        Hotkey = hotkey;
        _newHotkey = hotkey.Hotkey;
        _isGlobalHotkey = hotkey is GlobalHotkeyInfo;

        InstructionsText = hotkey switch
        {
            GlobalHotkeyInfo => "Press a key combination with at least one modifier (Ctrl, Alt, Shift, or Win), or perform a 3- or 4-finger touchpad gesture.",
            AppHotkeyInfo { FixedHotkey.IsValid: true } => "Press an extra key or shortcut to also trigger this action.",
            _ => "Press the key or shortcut you want to assign."
        };

        InitializeComponent();
        WindowHelper.CloakUntilRendered(this);

        if (Hotkey.DefaultHotkey == default)
        {
            ResetBtn.Visibility = Visibility.Collapsed;
            DeleteBtn.Content = "Clear";
        }

        UpdateUI();

        if (_isGlobalHotkey)
        {
            _hotkeyManager.OnGlobalHotkeyRecorded += OnGlobalHotkeyRecorded;
            _hotkeyManager.StartGlobalHotkeyRecording();
        }
        else
        {
            _hotkeyManager.SetGlobalHotkeysPaused(true);
        }

        PreviewKeyDown += OnDialogPreviewKeyDown;
    }

    private void OnDialogPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Prevent keys like Enter, Space, Tab, or Escape from activating dialog buttons unexpectedly
        e.Handled = true;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;

        // Bare Escape and Enter are reserved and cannot be assigned, so allow them to cancel/save the dialog
        if (modifiers == ModifierKeys.None)
        {
            if (key == Key.Escape)
            {
                StopRecording();
                Close();
                return;
            }

            if (key == Key.Return)
            {
                if (SaveBtn.IsEnabled)
                    Save(this, new RoutedEventArgs());
                return;
            }
        }

        if (_isGlobalHotkey)
            return;

        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed || key.IsModifierKey())
            return;

        _newHotkey = new Hotkey(key, modifiers);
        UpdateUI();
    }

    private void OnGlobalHotkeyRecorded(Hotkey recorded)
    {
        if (!recorded.IsValid)
            return;

        Dispatcher.InvokeAsync(() =>
        {
            if (_recordingStopped)
                return;

            _newHotkey = recorded;
            UpdateUI();
        });
    }

    private void Reset(object sender, RoutedEventArgs routedEventArgs)
    {
        _newHotkey = Hotkey.DefaultHotkey;
        UpdateUI();
    }

    private void Delete(object sender, RoutedEventArgs routedEventArgs)
    {
        _newHotkey = default;
        UpdateUI();
    }

    private void Cancel(object sender, RoutedEventArgs routedEventArgs)
    {
        StopRecording();
        Close();
    }

    private void Save(object sender, RoutedEventArgs routedEventArgs)
    {
        if (!_hotkeyManager.UpdateHotkey(Hotkey.Id, _newHotkey, out string? errorReason))
        {
            tbMsg.Text = errorReason ?? "Unable to save hotkey";
            SaveBtn.IsEnabled = false;
            Alert.Visibility = Visibility.Visible;
            TouchpadTip.Visibility = Visibility.Collapsed;
            return;
        }

        StopRecording();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        StopRecording();
        base.OnClosed(e);
    }

    private void StopRecording()
    {
        if (_recordingStopped)
            return;

        _recordingStopped = true;
        if (_isGlobalHotkey)
        {
            _hotkeyManager.OnGlobalHotkeyRecorded -= OnGlobalHotkeyRecorded;
            _hotkeyManager.StopGlobalHotkeyRecording();
        }
        else
        {
            _hotkeyManager.SetGlobalHotkeysPaused(false);
        }
    }

    private void UpdateUI()
    {
        ResetBtn.IsEnabled = _newHotkey != Hotkey.DefaultHotkey;
        DeleteBtn.IsEnabled = Hotkey.CanBeDisabled && _newHotkey.IsValid;

        if (!_newHotkey.IsValid)
        {
            KeysList.ItemsSource = NoneKeys;
            SaveBtn.IsEnabled = Hotkey.CanBeDisabled;
            Alert.Visibility = Visibility.Collapsed;
            TouchpadTip.Visibility = Visibility.Collapsed;
            return;
        }

        KeysList.ItemsSource = _newHotkey.ToDisplayParts();

        bool hotkeyAvailable = _hotkeyManager.IsHotkeyAvailable(Hotkey.Id, _newHotkey, out string? unavailabilityReason);
        if (!hotkeyAvailable)
        {
            tbMsg.Text = unavailabilityReason;
            SaveBtn.IsEnabled = false;
            Alert.Visibility = Visibility.Visible;
            TouchpadTip.Visibility = Visibility.Collapsed;
        }
        else
        {
            SaveBtn.IsEnabled = true;
            Alert.Visibility = Visibility.Collapsed;
            TouchpadTip.Visibility = _newHotkey.IsTouchpadGesture ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}

using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.DependencyInjection;
using Flow.Launcher.Core.Hotkeys;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.Dialogs;

public partial class HotkeyControlDialog : Window
{
    private readonly HotkeyManager _hotkeyManager = Ioc.Default.GetRequiredService<HotkeyManager>();
    private readonly bool _isGlobalHotkey;
    private Hotkey _newHotkey;
    private bool _recordingStopped;

    public string WindowTitle { get; }
    public string InstructionsText { get; }
    public HotkeyInfo Hotkey { get; init; }
    public ObservableCollection<string> KeysToDisplay { get; } = [];

    public HotkeyControlDialog(HotkeyInfo hotkey)
    {
        WindowTitle = hotkey.Name;
        Hotkey = hotkey;
        _newHotkey = hotkey.Hotkey;
        _isGlobalHotkey = hotkey is GlobalHotkeyInfo;

        InstructionsText = _isGlobalHotkey
            ? "Press a key combination with at least one modifier (Ctrl, Alt, Shift, or Win)."
            : "Press the key or shortcut you want to assign.";

        InitializeComponent();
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
        // Prevent keys like Enter, Space, Tab, or Escape from activating dialog buttons
        e.Handled = true;

        if (_isGlobalHotkey)
            return;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed || key.IsModifierKey())
            return;

        _newHotkey = new Hotkey(key, Keyboard.Modifiers);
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

        KeysToDisplay.Clear();
        if (!_newHotkey.IsValid)
        {
            KeysToDisplay.Add("None");
            SaveBtn.IsEnabled = Hotkey.CanBeDisabled;
            Alert.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (string key in _newHotkey.ToDisplayParts())
            KeysToDisplay.Add(key);

        bool hotkeyAvailable = _hotkeyManager.IsHotkeyAvailable(Hotkey.Id, _newHotkey, out string? unavailabilityReason);
        if (!hotkeyAvailable)
        {
            tbMsg.Text = unavailabilityReason;
            SaveBtn.IsEnabled = false;
            Alert.Visibility = Visibility.Visible;
        }
        else
        {
            SaveBtn.IsEnabled = true;
            Alert.Visibility = Visibility.Collapsed;
        }
    }
}

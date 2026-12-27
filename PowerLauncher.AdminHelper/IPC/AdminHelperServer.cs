using System.Collections.Frozen;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using PowerLauncher.Interop;
using PowerLauncher.Interop.Input;
using PowerLauncher.Interop.Programs;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.Hotkeys;

namespace PowerLauncher.AdminHelper.IPC;

public sealed class AdminHelperServer : IDisposable
{
    // Unassigned virtual key used to suppress Win Start Menu / Alt menu bar activation when swallowing a chord
    private const ushort MenuMaskVirtualKey = 0xFF;

    private readonly uint _clientProcessId;
    private readonly SecurityIdentifier _clientSid;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly KeyboardManager _keyboardManager = new();
    private readonly MouseManager _mouseManager = new();
    private readonly TouchpadGestureManager _touchpadGestureManager = new();
    private readonly Channel<string> _outboundChannel = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = true });

    private volatile FrozenSet<Hotkey> _registeredHotkeys = FrozenSet<Hotkey>.Empty;
    private volatile FrozenSet<Key> _capturedKeys = FrozenSet<Key>.Empty;
    private volatile bool _hasRegisteredTouchpadHotkeys;
    private volatile bool _isCapturingInput;
    private volatile bool _isRecording;
    private volatile bool _isPaused;
    private volatile bool _ignoreOnFullscreen;

    public AdminHelperServer(NamedPipeServerStream pipe, uint clientProcessId, SecurityIdentifier clientSid)
    {
        _clientProcessId = clientProcessId;
        _clientSid = clientSid;
        _reader = new StreamReader(pipe, leaveOpen: true);
        _writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        _keyboardManager.OnKeyDownIntercept += OnKeyDownIntercept;
        _keyboardManager.OnKeyDownHotkey += OnKeyDownHotkey;
        _keyboardManager.OnKeyUpHotkey += OnKeyUpHotkey;
        _mouseManager.OnMouseButton += OnCapturedMouseButton;
        _mouseManager.OnMouseWheel += OnCapturedMouseWheel;
        _touchpadGestureManager.OnGesture += OnTouchpadGesture;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        _keyboardManager.Initialize();

        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task writeLoopTask = WriteOutboundLoopAsync(linkedCts.Token);

        try
        {
            while (await _reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                AdminHelperMessage? message;
                try
                {
                    message = AdminHelperProtocol.Deserialize(line);
                }
                catch (JsonException)
                {
                    continue;
                }

                if (message is null)
                    continue;

                switch (message.Type)
                {
                    case AdminHelperMessageType.SetRegisteredHotkeys:
                        FrozenSet<Hotkey> registered = message.Hotkeys is { Length: > 0 } hotkeys
                            ? hotkeys
                                .Select(static h => ToHotkey(h.MainKey, h.Modifiers, h.Gesture))
                                .Where(static h => h.IsValidGlobalHotkey)
                                .ToFrozenSet()
                            : FrozenSet<Hotkey>.Empty;
                        _registeredHotkeys = registered;
                        _hasRegisteredTouchpadHotkeys = registered.Any(static h => h.IsTouchpadGesture);
                        UpdateTouchpadListenerState();
                        break;

                    case AdminHelperMessageType.SetRecordingMode:
                        _isRecording = message.Enabled;
                        UpdateTouchpadListenerState();
                        break;

                    case AdminHelperMessageType.SetPaused:
                        _isPaused = message.Enabled;
                        UpdateTouchpadListenerState();
                        break;

                    case AdminHelperMessageType.SetIgnoreHotkeysOnFullscreen:
                        _ignoreOnFullscreen = message.Enabled;
                        break;

                    case AdminHelperMessageType.RegisterScheduledTask:
                        using (WindowsIdentity currentIdentity = WindowsIdentity.GetCurrent())
                        {
                            if (currentIdentity.User == _clientSid)
                                AdminHelperTask.TryRegister(_clientSid);
                        }
                        break;

                    case AdminHelperMessageType.UnregisterScheduledTask:
                        AdminHelperTask.TryDelete(_clientSid);
                        break;

                    case AdminHelperMessageType.SetInputCapture:
                        SetInputCapture(message.Enabled, message.CaptureMouse, message.CaptureKeys);
                        break;

                    case AdminHelperMessageType.MoveCursor:
                        var (cursorX, cursorY) = ScreenColorSampler.GetCursorPosition();
                        ScreenColorSampler.SetCursorPosition(cursorX + message.X, cursorY + message.Y);
                        break;

                    case AdminHelperMessageType.SimulatePaste:
                        KeyboardManager.SimulatePaste();
                        break;
                }
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (OperationCanceledException) { }
        finally
        {
            SetInputCapture(enabled: false, captureMouse: false, captureKeys: null);
            _outboundChannel.Writer.TryComplete();
            await linkedCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await writeLoopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
        }
    }

    private async Task WriteOutboundLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (string json in _outboundChannel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await _writer.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected
        }
    }

    private void SetInputCapture(bool enabled, bool captureMouse, int[]? captureKeys)
    {
        if (enabled)
        {
            _capturedKeys = captureKeys is { Length: > 0 }
                ? captureKeys.Select(static k => (Key)k).ToFrozenSet()
                : FrozenSet<Key>.Empty;
            _isCapturingInput = true;
            UpdateMouseCaptureState(captureMouse);
        }
        else
        {
            _isCapturingInput = false;
            _capturedKeys = FrozenSet<Key>.Empty;
            UpdateMouseCaptureState(false);
        }
    }

    private void UpdateMouseCaptureState(bool enabled)
    {
        try
        {
            _mouseManager.SetEnabled(enabled);
        }
        catch
        {
            // Keep keyboard hotkeys working even if mouse hook registration fails
        }
    }

    private bool OnKeyDownIntercept(Key key, ModifierKeys modifiers)
    {
        if (!_isCapturingInput || _isRecording)
            return false;

        // Let chords involving Ctrl, Alt, or Win (such as Alt+Tab or global hotkeys) pass through
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != ModifierKeys.None)
            return false;

        if (!_capturedKeys.Contains(key))
            return false;

        ProcessHelper.AllowSetForegroundWindow(_clientProcessId);
        EnqueueMessage(new AdminHelperMessage
        {
            Type = AdminHelperMessageType.CapturedKeyDown,
            MainKey = (int)key,
            Modifiers = (int)modifiers
        });
        return true;
    }

    private bool OnCapturedMouseButton(CapturedMouseButtonEvent e)
    {
        if (!_isCapturingInput)
            return false;

        if (!e.IsDown)
            ProcessHelper.AllowSetForegroundWindow(_clientProcessId);

        EnqueueMessage(new AdminHelperMessage
        {
            Type = AdminHelperMessageType.CapturedMouseButton,
            MouseButton = (int)e.Button,
            IsDown = e.IsDown,
            X = e.X,
            Y = e.Y
        });
        return true;
    }

    private bool OnCapturedMouseWheel(CapturedMouseWheelEvent e)
    {
        if (!_isCapturingInput)
            return false;

        EnqueueMessage(new AdminHelperMessage
        {
            Type = AdminHelperMessageType.CapturedMouseWheel,
            WheelDelta = e.Delta,
            X = e.X,
            Y = e.Y
        });
        return true;
    }

    private bool OnKeyDownHotkey(Hotkey hotkey)
    {
        if (_isRecording)
        {
            MaskModifierMenuIfNeeded(hotkey.Modifiers);
            EnqueueHotkey(AdminHelperMessageType.HotkeyRecorded, hotkey);
            return true;
        }

        if (_isPaused || !_registeredHotkeys.Contains(hotkey))
            return false;

        if (_ignoreOnFullscreen && WindowHelper.IsWindowFullscreen(WindowHelper.GetForegroundWindow()))
            return false;

        MaskModifierMenuIfNeeded(hotkey.Modifiers);
        ProcessHelper.AllowSetForegroundWindow(_clientProcessId);
        EnqueueHotkey(AdminHelperMessageType.HotkeyTriggered, hotkey);
        return true;
    }

    private bool OnKeyUpHotkey(Hotkey hotkey, Key releasedKey)
    {
        // Modifier + MainKey hotkeys are triggered and suppressed on KeyDown.
        // KeyUp only handles modifier-only hotkeys (e.g. Win, Win+Shift).
        if (hotkey.MainKey != Key.None)
            return false;

        if (_isRecording)
        {
            bool isStandaloneWin = hotkey.Modifiers == ModifierKeys.Windows;
            if (isStandaloneWin)
                SuppressWindowsKeyStartMenu(releasedKey);

            EnqueueHotkey(AdminHelperMessageType.HotkeyRecorded, hotkey);
            return isStandaloneWin;
        }

        if (_isPaused || !_registeredHotkeys.Contains(hotkey))
            return false;

        if (_ignoreOnFullscreen && WindowHelper.IsWindowFullscreen(WindowHelper.GetForegroundWindow()))
            return false;

        bool isWindowsKey = hotkey.Modifiers == ModifierKeys.Windows;
        if (isWindowsKey)
            SuppressWindowsKeyStartMenu(releasedKey);

        ProcessHelper.AllowSetForegroundWindow(_clientProcessId);
        EnqueueHotkey(AdminHelperMessageType.HotkeyTriggered, hotkey);
        return isWindowsKey;
    }

    private static void MaskModifierMenuIfNeeded(ModifierKeys modifiers)
    {
        if (modifiers.HasFlag(ModifierKeys.Windows) || modifiers.HasFlag(ModifierKeys.Alt))
        {
            KeyboardManager.SimulateVirtualKeyEvent(MenuMaskVirtualKey, isKeyUp: false);
            KeyboardManager.SimulateVirtualKeyEvent(MenuMaskVirtualKey, isKeyUp: true);
        }
    }

    private static void SuppressWindowsKeyStartMenu(Key releasedKey)
    {
        // Since we block the Windows key's KEYUP event, simulate Alt+Win release
        // so the OS releases the key without opening the Start Menu.
        Key winKey = releasedKey is Key.LWin or Key.RWin ? releasedKey : Key.LWin;
        KeyboardManager.SimulateKeyEvent(Key.LeftAlt, isKeyUp: false);
        KeyboardManager.SimulateKeyEvent(winKey, isKeyUp: true);
        KeyboardManager.SimulateKeyEvent(Key.LeftAlt, isKeyUp: true);
    }

    private static Hotkey ToHotkey(int mainKey, int modifiers, int gesture) =>
        gesture != 0
            ? new Hotkey((TouchpadGesture)gesture)
            : new Hotkey((Key)mainKey, (ModifierKeys)modifiers);

    private void UpdateTouchpadListenerState()
    {
        try
        {
            bool shouldListen = _isRecording || (!_isPaused && _hasRegisteredTouchpadHotkeys);
            _touchpadGestureManager.SetEnabled(shouldListen);
        }
        catch
        {
            // Keep keyboard hotkeys working even if touchpad Raw Input registration fails
        }
    }

    private void OnTouchpadGesture(TouchpadGesture gesture)
    {
        Hotkey hotkey = new(gesture);

        if (_isRecording)
        {
            EnqueueHotkey(AdminHelperMessageType.HotkeyRecorded, hotkey);
            return;
        }

        if (_isPaused || !_registeredHotkeys.Contains(hotkey))
            return;

        if (_ignoreOnFullscreen && WindowHelper.IsWindowFullscreen(WindowHelper.GetForegroundWindow()))
            return;

        ProcessHelper.AllowSetForegroundWindow(_clientProcessId);
        EnqueueHotkey(AdminHelperMessageType.HotkeyTriggered, hotkey);
    }

    private void EnqueueHotkey(AdminHelperMessageType type, Hotkey hotkey)
    {
        EnqueueMessage(new AdminHelperMessage
        {
            Type = type,
            MainKey = (int)hotkey.MainKey,
            Modifiers = (int)hotkey.Modifiers,
            Gesture = (int)hotkey.Gesture
        });
    }

    private void EnqueueMessage(AdminHelperMessage message)
    {
        string json = AdminHelperProtocol.Serialize(message);
        _outboundChannel.Writer.TryWrite(json);
    }

    public void Dispose()
    {
        _isCapturingInput = false;
        _capturedKeys = FrozenSet<Key>.Empty;
        _keyboardManager.OnKeyDownIntercept -= OnKeyDownIntercept;
        _keyboardManager.OnKeyDownHotkey -= OnKeyDownHotkey;
        _keyboardManager.OnKeyUpHotkey -= OnKeyUpHotkey;
        _keyboardManager.Dispose();
        _mouseManager.OnMouseButton -= OnCapturedMouseButton;
        _mouseManager.OnMouseWheel -= OnCapturedMouseWheel;
        _mouseManager.Dispose();
        _touchpadGestureManager.OnGesture -= OnTouchpadGesture;
        _touchpadGestureManager.Dispose();
        _reader.Dispose();
        _writer.Dispose();
    }
}

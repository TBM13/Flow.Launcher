using System.IO.Pipes;
using System.Text.Json;
using System.Windows.Input;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.AdminHelper.IPC;

public sealed class AdminHelperClient : IDisposable
{
    private readonly Lock _writeLock = new();
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private NamedPipeClientStream? _pipe;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private bool _initialized;
    private volatile bool _isDisposed;

    /// <summary>
    /// Invoked when a registered global hotkey is triggered.
    /// </summary>
    /// <remarks>Subscribers should catch and log exceptions.</remarks>
    public event Action<Hotkey>? OnHotkeyTriggered;

    /// <summary>
    /// Invoked when a global hotkey combination is captured while recording mode is active.
    /// </summary>
    /// <remarks>Subscribers should catch and log exceptions.</remarks>
    public event Action<Hotkey>? OnHotkeyRecorded;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (_initialized)
            throw new InvalidOperationException("Already initialized");

        NamedPipeClientStream pipe = new(
            ".", AdminHelperProtocol.GetCurrentUserPipeName(), PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(TimeSpan.FromSeconds(7), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            pipe.Dispose();
            throw;
        }

        _pipe = pipe;
        _reader = new StreamReader(pipe, leaveOpen: true);
        _writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        _initialized = true;
        _ = Task.Run(ReadMessagesAsync);
    }

    private async Task ReadMessagesAsync()
    {
        try
        {
            while (await _reader!.ReadLineAsync(_cancellationTokenSource.Token).ConfigureAwait(false) is { } line)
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
                    case AdminHelperMessageType.HotkeyTriggered:
                        OnHotkeyTriggered?.Invoke(ToHotkey(message));
                        break;

                    case AdminHelperMessageType.HotkeyRecorded:
                        OnHotkeyRecorded?.Invoke(ToHotkey(message));
                        break;
                }
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Updates the set of active global hotkeys monitored and suppressed by AdminHelper.
    /// </summary>
    public void SetRegisteredHotkeys(IReadOnlyCollection<Hotkey> hotkeys)
    {
        EnsureInitialized();
        SendMessage(new AdminHelperMessage
        {
            Type = AdminHelperMessageType.SetRegisteredHotkeys,
            Hotkeys = [.. hotkeys.Select(static h => new AdminHelperHotkey((int)h.MainKey, (int)h.Modifiers, (int)h.Gesture))]
        });
    }

    private static Hotkey ToHotkey(AdminHelperMessage message) =>
        message.Gesture != 0
            ? new Hotkey((TouchpadGesture)message.Gesture)
            : new Hotkey((Key)message.MainKey, (ModifierKeys)message.Modifiers);

    /// <summary>
    /// Enables or disables global hotkey recording mode.
    /// </summary>
    public void SetRecordingMode(bool enabled)
    {
        EnsureInitialized();
        SendMessage(new AdminHelperMessage
        {
            Type = AdminHelperMessageType.SetRecordingMode,
            Enabled = enabled
        });
    }

    /// <summary>
    /// Pauses or resumes global hotkey triggering and suppression.
    /// </summary>
    public void SetPaused(bool paused)
    {
        EnsureInitialized();
        SendMessage(new AdminHelperMessage
        {
            Type = AdminHelperMessageType.SetPaused,
            Enabled = paused
        });
    }

    /// <summary>
    /// Configures whether global hotkeys should be ignored when a fullscreen window is active.
    /// </summary>
    public void SetIgnoreHotkeysOnFullscreen(bool ignore)
    {
        EnsureInitialized();
        SendMessage(new AdminHelperMessage
        {
            Type = AdminHelperMessageType.SetIgnoreHotkeysOnFullscreen,
            Enabled = ignore
        });
    }

    /// <summary>
    /// Registers or unregisters the AdminHelper scheduled task.
    /// </summary>
    public void SetScheduledTask(bool enabled)
    {
        EnsureInitialized();
        SendMessage(new AdminHelperMessage
        {
            Type = enabled ? AdminHelperMessageType.RegisterScheduledTask : AdminHelperMessageType.UnregisterScheduledTask
        });
    }

    private void EnsureInitialized()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!_initialized)
            throw new InvalidOperationException("Not initialized");
    }

    private void SendMessage(AdminHelperMessage message)
    {
        string json = AdminHelperProtocol.Serialize(message);
        lock (_writeLock)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            _writer!.WriteLine(json);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, true))
            return;

        // No need to dispose reader & writer since they were created
        // with leaveOpen: true and disposing them could cause issues

        _cancellationTokenSource.Cancel();
        _pipe?.Dispose();
        _cancellationTokenSource.Dispose();
    }
}

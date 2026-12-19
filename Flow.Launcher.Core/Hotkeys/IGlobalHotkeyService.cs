using Flow.Launcher.AdminHelper.IPC;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.Core.Hotkeys;

/// <summary>
/// Abstraction over the global keyboard hook transport (AdminHelper) for testability and decoupling.
/// </summary>
public interface IGlobalHotkeyService : IDisposable
{
    event Action<Hotkey>? OnHotkeyTriggered;
    event Action<Hotkey>? OnHotkeyRecorded;

    void Initialize();
    void SetRegisteredHotkeys(IReadOnlyCollection<Hotkey> hotkeys);
    void SetRecordingMode(bool recording);
    void SetPaused(bool paused);
    void SetIgnoreHotkeysOnFullscreen(bool ignore);
}

public sealed class AdminHelperGlobalHotkeyService(AdminHelperClient client) : IGlobalHotkeyService
{
    public event Action<Hotkey>? OnHotkeyTriggered
    {
        add => client.OnHotkeyTriggered += value;
        remove => client.OnHotkeyTriggered -= value;
    }

    public event Action<Hotkey>? OnHotkeyRecorded
    {
        add => client.OnHotkeyRecorded += value;
        remove => client.OnHotkeyRecorded -= value;
    }

    public void Initialize() => client.InitializeAsync().GetAwaiter().GetResult();

    public void SetRegisteredHotkeys(IReadOnlyCollection<Hotkey> hotkeys) => client.SetRegisteredHotkeys(hotkeys);

    public void SetRecordingMode(bool recording) => client.SetRecordingMode(recording);

    public void SetPaused(bool paused) => client.SetPaused(paused);

    public void SetIgnoreHotkeysOnFullscreen(bool ignore) => client.SetIgnoreHotkeysOnFullscreen(ignore);

    public void Dispose() => client.Dispose();
}

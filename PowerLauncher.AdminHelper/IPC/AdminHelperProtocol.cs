using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PowerLauncher.AdminHelper.IPC;

public enum AdminHelperMessageType
{
    HotkeyTriggered,
    HotkeyRecorded,

    SetRegisteredHotkeys,
    SetRecordingMode,
    SetPaused,
    SetIgnoreHotkeysOnFullscreen,

    RegisterScheduledTask,
    UnregisterScheduledTask,

    SetInputCapture,
    CapturedMouseButton,
    CapturedMouseWheel,
    CapturedKeyDown,
    MoveCursor,
    SimulatePaste
}

public readonly record struct AdminHelperHotkey(int MainKey, int Modifiers, int Gesture = 0);

public sealed record AdminHelperMessage
{
    public AdminHelperMessageType Type { get; init; }
    public int MainKey { get; init; }
    public int Modifiers { get; init; }
    public int Gesture { get; init; }
    public bool Enabled { get; init; }
    public AdminHelperHotkey[]? Hotkeys { get; init; }
    public bool CaptureMouse { get; init; }
    public int[]? CaptureKeys { get; init; }
    public int MouseButton { get; init; }
    public bool IsDown { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int WheelDelta { get; init; }
}

public static class AdminHelperProtocol
{
    public static string Serialize(AdminHelperMessage message) =>
        JsonSerializer.Serialize(message, AdminHelperJsonContext.Default.AdminHelperMessage);

    public static AdminHelperMessage? Deserialize(string json) =>
        JsonSerializer.Deserialize(json, AdminHelperJsonContext.Default.AdminHelperMessage);

    public static string GetCurrentUserPipeName()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        using Process process = Process.GetCurrentProcess();
        string sid = identity.User?.Value ?? Environment.UserName;
        return GetPipeName(process.SessionId, sid);
    }

    public static string GetPipeName(int sessionId, string userSid) =>
        $"PowerLauncher.AdminHelper.{sessionId}.{userSid}";
}

[JsonSerializable(typeof(AdminHelperMessage))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
internal partial class AdminHelperJsonContext : JsonSerializerContext
{
}

using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Flow.Launcher.AdminHelper.IPC;

public enum AdminHelperMessageType
{
    HotkeyTriggered,
    HotkeyRecorded,

    SetRegisteredHotkeys,
    SetRecordingMode,
    SetPaused,
    SetIgnoreHotkeysOnFullscreen,

    RegisterScheduledTask,
    UnregisterScheduledTask
}

public readonly record struct AdminHelperHotkey(int MainKey, int Modifiers);

public sealed record AdminHelperMessage
{
    public AdminHelperMessageType Type { get; init; }
    public int MainKey { get; init; }
    public int Modifiers { get; init; }
    public bool Enabled { get; init; }
    public AdminHelperHotkey[]? Hotkeys { get; init; }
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
        $"Flow.Launcher.AdminHelper.{sessionId}.{userSid}";
}

[JsonSerializable(typeof(AdminHelperMessage))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
internal partial class AdminHelperJsonContext : JsonSerializerContext
{
}

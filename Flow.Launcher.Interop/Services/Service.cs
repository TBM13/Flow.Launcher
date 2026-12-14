namespace Flow.Launcher.Interop.Services;

public enum ServiceState
{
    Unknown = 0,
    Stopped = 1,
    StartPending = 2,
    StopPending = 3,
    Running = 4,
    ContinuePending = 5,
    PausePending = 6,
    Paused = 7
}

public static class ServiceStateExtensions
{
    extension(ServiceState state)
    {
        public bool IsPending => state is ServiceState.StartPending or ServiceState.StopPending
            or ServiceState.ContinuePending or ServiceState.PausePending;

        public bool IsPendingForTarget(ServiceState targetState) => state switch
        {
            ServiceState.StartPending => targetState == ServiceState.Running,
            ServiceState.StopPending => targetState == ServiceState.Stopped,
            ServiceState.ContinuePending => targetState == ServiceState.Running,
            ServiceState.PausePending => targetState == ServiceState.Paused,
            _ => false
        };
    }
}

public enum ServiceStartType
{
    Unknown = -1,
    Boot = 0,
    System = 1,
    Automatic = 2,
    Manual = 3,
    Disabled = 4
}

public enum ServiceKind
{
    Unknown,
    Win32OwnProcess,
    Win32ShareProcess,
    UserOwnProcess,
    UserShareProcess,
    KernelDriver,
    FileSystemDriver
}

public sealed record ServiceConfigSummary(
    ServiceStartType StartType,
    bool IsDelayedAutoStart,
    bool HasTriggers,
    string? IconPath = null);

public sealed record ServiceDependency(
    string ServiceName,
    string DisplayName,
    bool IsGroup);

/// <summary>
/// Represents a Windows service enumerated from the Service Control Manager (SCM).
/// </summary>
public sealed record ServiceInfo(
    string ServiceName,
    string DisplayName,
    ServiceState State,
    uint ProcessId,
    ServiceKind Kind,
    bool IsInteractive,
    bool CanStop,
    bool CanPauseAndContinue,
    ServiceStartType StartType,
    bool IsDelayedAutoStart,
    bool HasTriggers,
    string? IconPath = null)
{
    public bool IsRunning => State == ServiceState.Running;
    public bool IsStopped => State == ServiceState.Stopped;
    public bool IsPaused => State == ServiceState.Paused;
    public bool IsPending => State.IsPending;
    public bool IsActive => State is not ServiceState.Stopped and not ServiceState.StopPending and not ServiceState.Unknown;
    public bool IsDisabled => StartType == ServiceStartType.Disabled;

    public string FormattedState => State switch
    {
        ServiceState.Stopped => "Stopped",
        ServiceState.StartPending => "Starting",
        ServiceState.StopPending => "Stopping",
        ServiceState.Running => "Running",
        ServiceState.ContinuePending => "Resuming",
        ServiceState.PausePending => "Pausing",
        ServiceState.Paused => "Paused",
        _ => "Unknown"
    };

    public string FormattedStartType => StartType switch
    {
        ServiceStartType.Boot => "Boot",
        ServiceStartType.System => "System",
        ServiceStartType.Automatic when IsDelayedAutoStart && HasTriggers => "Automatic (Delayed, Trigger Start)",
        ServiceStartType.Automatic when IsDelayedAutoStart => "Automatic (Delayed Start)",
        ServiceStartType.Automatic when HasTriggers => "Automatic (Trigger Start)",
        ServiceStartType.Automatic => "Automatic",
        ServiceStartType.Manual when HasTriggers => "Manual (Trigger Start)",
        ServiceStartType.Manual => "Manual",
        ServiceStartType.Disabled => "Disabled",
        _ => "Unknown"
    };

    public string FormattedKind => Kind switch
    {
        ServiceKind.Win32OwnProcess => "Own Process",
        ServiceKind.Win32ShareProcess => "Shared Process",
        ServiceKind.UserOwnProcess => "User Service (Own Process)",
        ServiceKind.UserShareProcess => "User Service (Shared Process)",
        ServiceKind.KernelDriver => "Kernel Driver",
        ServiceKind.FileSystemDriver => "File System Driver",
        _ => "Unknown"
    };

    public override string ToString() => $"{DisplayName} ({ServiceName})";
}

/// <summary>
/// Detailed configuration, path, process, and dependency metadata for a Windows service.
/// </summary>
public sealed record ServiceDetails(
    string ServiceName,
    string? Description,
    string? BinaryPathName,
    string? ExecutablePath,
    string? ServiceDllPath,
    string? LogOnAs,
    string? LoadOrderGroup,
    uint TriggerCount,
    IReadOnlyList<ServiceDependency> Dependencies,
    IReadOnlyList<ServiceDependency> Dependents)
{
    public string RegistryKeyPath => $@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\{ServiceName}";
}

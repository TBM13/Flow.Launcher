using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using Flow.Launcher.Interop.Services;

namespace Flow.Launcher.Plugin.WindowsServices;

public enum ServiceAction
{
    Start,
    Stop,
    Restart,
    Pause,
    Continue,

    SetAutomatic,
    SetAutomaticDelayed,
    SetManual,
    SetDisabled,

    EnableAndStartAutomatic,
    EnableAndStartAutomaticDelayed,
    EnableAndStartManual,
    DisableAndStop
}

public readonly record struct ServiceActionResult(
    bool Succeeded,
    bool Cancelled,
    string? ErrorMessage)
{
    public static ServiceActionResult Success() => new(true, false, null);
    public static ServiceActionResult UserCancelled() => new(false, true, null);
    public static ServiceActionResult Failed(string errorMessage) => new(false, false, errorMessage);
}

public sealed record ServicesSnapshot(
    IReadOnlyList<ServiceInfo> Services,
    IReadOnlyDictionary<string, string> DisplayNameMap);

/// <summary>
/// Manages service enumeration, startup configuration caching, and elevated service control operations.
/// </summary>
public sealed class ServiceManager
{
    private const int ErrorCancelled = 1223;
    private const int ErrorServiceAlreadyRunning = 1056;
    private const int ErrorServiceNotActive = 1062;
    private static readonly TimeSpan ConfigCacheTtl = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StateWaitTimeout = TimeSpan.FromSeconds(15);

    private readonly Lock _cacheLock = new();
    private Dictionary<string, ServiceConfigSummary>? _cachedConfigs;
    private static readonly TimeSpan SnapshotCacheTtl = TimeSpan.FromMilliseconds(1500);
    private ServicesSnapshot? _cachedSnapshot;
    private long _snapshotTimestampTick;
    private long _cacheTimestampTick;

    public void InvalidateCache()
    {
        lock (_cacheLock)
        {
            _cachedConfigs = null;
            _cachedSnapshot = null;
            _cacheTimestampTick = 0;
            _snapshotTimestampTick = 0;
        }
    }

    public ServicesSnapshot GetServicesSnapshot(bool forceRefresh = false)
    {
        lock (_cacheLock)
        {
            long now = Environment.TickCount64;
            if (!forceRefresh
                && _cachedSnapshot is not null
                && now - _snapshotTimestampTick < (long)SnapshotCacheTtl.TotalMilliseconds)
            {
                return _cachedSnapshot;
            }

            bool isConfigExpired = _cachedConfigs is null
                || now - _cacheTimestampTick >= (long)ConfigCacheTtl.TotalMilliseconds;

            Dictionary<string, ServiceConfigSummary>? configsToUse =
                forceRefresh || isConfigExpired ? null : _cachedConfigs;
            Dictionary<string, ServiceConfigSummary>? updatedConfigs = configsToUse is null
                ? new Dictionary<string, ServiceConfigSummary>(StringComparer.OrdinalIgnoreCase)
                : null;

            List<ServiceInfo> services = ServiceHelper.GetServices(configsToUse, updatedConfigs);

            long refreshedTick = Environment.TickCount64;
            if (updatedConfigs is not null)
            {
                _cachedConfigs = updatedConfigs;
                _cacheTimestampTick = refreshedTick;
            }

            Dictionary<string, string> displayNameMap = new(services.Count, StringComparer.OrdinalIgnoreCase);
            foreach (ServiceInfo svc in services)
                displayNameMap[svc.ServiceName] = svc.DisplayName;

            ServicesSnapshot snapshot = new(services, displayNameMap);
            _cachedSnapshot = snapshot;
            _snapshotTimestampTick = refreshedTick;
            return snapshot;
        }
    }

    public async Task<ServiceActionResult> ExecuteActionAsync(
        ServiceInfo service,
        ServiceAction action,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (IsCompoundAction(action))
            {
                string script = BuildElevatedPowerShellScript(service.ServiceName, action);
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
                string psPath = Path.Combine(
                    Environment.SystemDirectory,
                    "WindowsPowerShell",
                    "v1.0",
                    "powershell.exe");

                int exitCode = await RunElevatedProcessAsync(
                    psPath,
                    ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded],
                    cancellationToken).ConfigureAwait(false);

                if (exitCode != 0)
                    return ServiceActionResult.Failed(FormatExitCodeError(exitCode));
            }
            else
            {
                string scPath = Path.Combine(Environment.SystemDirectory, "sc.exe");
                string[] args = BuildScArguments(service.ServiceName, action);

                int exitCode = await RunElevatedProcessAsync(scPath, args, cancellationToken).ConfigureAwait(false);
                if (!IsAcceptableScExitCode(action, exitCode))
                    return ServiceActionResult.Failed(FormatExitCodeError(exitCode));
            }

            ServiceState? expectedState = GetExpectedPostActionState(action);
            if (expectedState is not null)
            {
                await ServiceHelper.WaitForStateAsync(
                    service.ServiceName,
                    expectedState.Value,
                    StateWaitTimeout,
                    cancellationToken).ConfigureAwait(false);
            }

            InvalidateCache();
            return ServiceActionResult.Success();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return ServiceActionResult.UserCancelled();
        }
        catch (OperationCanceledException)
        {
            return ServiceActionResult.UserCancelled();
        }
        catch (Exception ex)
        {
            return ServiceActionResult.Failed(ex.Message);
        }
    }

    public static string BuildElevatedPowerShellScript(string serviceName, ServiceAction action)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceName);
        string escapedName = EscapePowerShellSingleQuoted(serviceName);

        return action switch
        {
            ServiceAction.Restart => $$"""
                $ErrorActionPreference = 'Stop'
                Add-Type -AssemblyName System.ServiceProcess
                $svc = [System.ServiceProcess.ServiceController]::new('{{escapedName}}')
                try {
                    if ($svc.Status -ne 'Stopped') {
                        if ($svc.Status -ne 'StopPending') { $svc.Stop() }
                        $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
                    }
                    $svc.Start()
                    $svc.WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
                } finally {
                    $svc.Dispose()
                }
                """,

            ServiceAction.EnableAndStartAutomatic => BuildEnableAndStartScript(escapedName, "auto"),
            ServiceAction.EnableAndStartAutomaticDelayed => BuildEnableAndStartScript(escapedName, "delayed-auto"),
            ServiceAction.EnableAndStartManual => BuildEnableAndStartScript(escapedName, "demand"),

            ServiceAction.DisableAndStop => $$"""
                $sc = Join-Path $env:SystemRoot 'System32\sc.exe'
                & $sc config '{{escapedName}}' start= disabled
                if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
                & $sc stop '{{escapedName}}'
                if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne {{ErrorServiceNotActive}}) { exit $LASTEXITCODE }
                """,

            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Action does not require a compound script.")
        };
    }

    private static string BuildEnableAndStartScript(string escapedName, string scStartMode) => $$"""
        $sc = Join-Path $env:SystemRoot 'System32\sc.exe'
        & $sc config '{{escapedName}}' start= {{scStartMode}}
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        & $sc start '{{escapedName}}'
        if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne {{ErrorServiceAlreadyRunning}}) { exit $LASTEXITCODE }
        """;

    private static string EscapePowerShellSingleQuoted(string value)
        => value.Replace("'", "''", StringComparison.Ordinal);

    private static bool IsCompoundAction(ServiceAction action) => action is
        ServiceAction.Restart or
        ServiceAction.EnableAndStartAutomatic or
        ServiceAction.EnableAndStartAutomaticDelayed or
        ServiceAction.EnableAndStartManual or
        ServiceAction.DisableAndStop;

    private static string[] BuildScArguments(string serviceName, ServiceAction action) => action switch
    {
        ServiceAction.Start => ["start", serviceName],
        ServiceAction.Stop => ["stop", serviceName],
        ServiceAction.Pause => ["pause", serviceName],
        ServiceAction.Continue => ["continue", serviceName],
        ServiceAction.SetAutomatic => ["config", serviceName, "start=", "auto"],
        ServiceAction.SetAutomaticDelayed => ["config", serviceName, "start=", "delayed-auto"],
        ServiceAction.SetManual => ["config", serviceName, "start=", "demand"],
        ServiceAction.SetDisabled => ["config", serviceName, "start=", "disabled"],
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    private static bool IsAcceptableScExitCode(ServiceAction action, int exitCode)
    {
        if (exitCode == 0)
            return true;

        return (action == ServiceAction.Start && exitCode == ErrorServiceAlreadyRunning)
            || (action == ServiceAction.Stop && exitCode == ErrorServiceNotActive);
    }

    private static ServiceState? GetExpectedPostActionState(ServiceAction action) => action switch
    {
        ServiceAction.Start or ServiceAction.Continue or ServiceAction.Restart
            or ServiceAction.EnableAndStartAutomatic or ServiceAction.EnableAndStartAutomaticDelayed
            or ServiceAction.EnableAndStartManual => ServiceState.Running,
        ServiceAction.Stop or ServiceAction.DisableAndStop => ServiceState.Stopped,
        ServiceAction.Pause => ServiceState.Paused,
        _ => null
    };

    private static string FormatExitCodeError(int exitCode)
    {
        string message = new Win32Exception(exitCode).Message;
        return string.IsNullOrWhiteSpace(message)
            ? $"Command exited with code {exitCode}."
            : $"{message} (Exit code {exitCode})";
    }

    private static Task<int> RunElevatedProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
        => Interop.Programs.ProcessHelper.RunElevatedAsync(fileName, arguments, cancellationToken);
}

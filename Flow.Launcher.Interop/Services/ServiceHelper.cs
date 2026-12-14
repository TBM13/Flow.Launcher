using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Flow.Launcher.Interop.Shell;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Services;

namespace Flow.Launcher.Interop.Services;

/// <summary>
/// Low-level Win32 Service Control Manager (SCM) interop helpers.
/// </summary>
public static class ServiceHelper
{
    private const int DefaultEnumBufferBytes = 64 * 1024;
    private const uint MaxEnumBufferBytes = 256 * 1024;
    private const int DefaultConfigBufferBytes = 8 * 1024;
    private const string ServicesRegistryPath = @"SYSTEM\CurrentControlSet\Services";

    private static readonly string WindowsDirectory =
        Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public static readonly string SvchostPath =
        Path.Combine(Environment.SystemDirectory, "svchost.exe");

    private readonly record struct RawServiceEntry(
        string ServiceName,
        string DisplayName,
        ServiceState State,
        uint ProcessId,
        ServiceKind Kind,
        bool IsInteractive,
        bool IsUserInstance,
        bool CanStop,
        bool CanPauseAndContinue);

    private readonly record struct ParsedServiceConfig(
        ServiceStartType StartType,
        string? BinaryPathName,
        string? LogOnAs,
        string? LoadOrderGroup,
        List<ServiceDependency>? Dependencies,
        bool IsUserInstance);

    /// <summary>
    /// Enumerates all Win32 services on the local machine via the Service Control Manager.
    /// </summary>
    /// <param name="cachedConfigs">Optional cached startup configurations keyed by service name (OrdinalIgnoreCase) to avoid per-service config queries.</param>
    /// <param name="updatedConfigs">Optional dictionary populated with each service's queried startup configuration.</param>
    public static unsafe List<ServiceInfo> GetServices(
    IReadOnlyDictionary<string, ServiceConfigSummary>? cachedConfigs = null,
    Dictionary<string, ServiceConfigSummary>? updatedConfigs = null)
    {
        using CloseServiceHandleSafeHandle scmHandle = OpenScManager(
            PInvoke.SC_MANAGER_CONNECT | PInvoke.SC_MANAGER_ENUMERATE_SERVICE);

        List<RawServiceEntry> rawEntries = [];
        byte[] enumBuffer = ArrayPool<byte>.Shared.Rent(DefaultEnumBufferBytes);
        try
        {
            uint resumeHandle = 0;

            while (true)
            {
                uint cbBufSize = Math.Min((uint)enumBuffer.Length, MaxEnumBufferBytes);
                uint bytesNeeded;
                uint servicesReturned;
                bool ok;
                WIN32_ERROR error = WIN32_ERROR.ERROR_SUCCESS;

                fixed (byte* bufferPtr = enumBuffer)
                {
                    ok = PInvoke.EnumServicesStatusEx(
                        scmHandle,
                        SC_ENUM_TYPE.SC_ENUM_PROCESS_INFO,
                        ENUM_SERVICE_TYPE.SERVICE_WIN32,
                        ENUM_SERVICE_STATE.SERVICE_STATE_ALL,
                        bufferPtr,
                        cbBufSize,
                        out bytesNeeded,
                        out servicesReturned,
                        ref resumeHandle,
                        null);

                    if (!ok)
                        error = (WIN32_ERROR)Marshal.GetLastPInvokeError();

                    if ((ok || error == WIN32_ERROR.ERROR_MORE_DATA) && servicesReturned > 0)
                    {
                        ExtractRawEntries(
                            (ENUM_SERVICE_STATUS_PROCESSW*)bufferPtr,
                            (int)servicesReturned,
                            rawEntries);
                    }
                }

                if (ok)
                    break;

                if (error != WIN32_ERROR.ERROR_MORE_DATA)
                    throw new Win32Exception((int)error);

                // Only grow the buffer when not even a single entry fit on this page.
                // Otherwise reuse the buffer with the updated resumeHandle.
                if (servicesReturned == 0)
                {
                    if (bytesNeeded <= cbBufSize || cbBufSize >= MaxEnumBufferBytes)
                        throw new Win32Exception((int)error);

                    GrowPooledBuffer(ref enumBuffer, Math.Min(bytesNeeded, MaxEnumBufferBytes));
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(enumBuffer);
        }

        // enumBuffer is now unpinned and returned; resolve per-service configs
        List<ServiceInfo> results = [with(rawEntries.Count)];
        updatedConfigs?.EnsureCapacity(rawEntries.Count);
        bool sameConfigDict = updatedConfigs is not null && ReferenceEquals(cachedConfigs, updatedConfigs);
        HashSet<string>? seenServiceNames = sameConfigDict && updatedConfigs!.Count > 0
            ? new HashSet<string>(rawEntries.Count, updatedConfigs.Comparer)
            : null;
        byte[]? configBuffer = null;
        RegistryKey? servicesRootKey = null;
        bool triedOpenServicesRootKey = false;
        SC_HANDLE rawScmHandle = default;
        bool scmAddedRef = false;
        try
        {
            foreach (RawServiceEntry entry in rawEntries)
            {
                seenServiceNames?.Add(entry.ServiceName);

                if (cachedConfigs is not null && cachedConfigs.TryGetValue(entry.ServiceName, out ServiceConfigSummary? config))
                {
                    if (!sameConfigDict)
                        updatedConfigs?[entry.ServiceName] = config;
                }
                else
                {
                    configBuffer ??= ArrayPool<byte>.Shared.Rent(DefaultConfigBufferBytes);
                    if (!triedOpenServicesRootKey)
                    {
                        servicesRootKey = TryOpenSubKey(Registry.LocalMachine, ServicesRegistryPath);
                        triedOpenServicesRootKey = true;
                    }

                    if (!scmAddedRef)
                    {
                        scmHandle.DangerousAddRef(ref scmAddedRef);
                        rawScmHandle = (SC_HANDLE)scmHandle.DangerousGetHandle();
                    }

                    config = QueryConfigSummary(
                        rawScmHandle,
                        entry.ServiceName,
                        entry.IsUserInstance,
                        servicesRootKey,
                        ref configBuffer);

                    updatedConfigs?[entry.ServiceName] = config;
                }

                results.Add(new ServiceInfo(
                    entry.ServiceName,
                    entry.DisplayName,
                    entry.State,
                    entry.ProcessId,
                    entry.Kind,
                    entry.IsInteractive,
                    entry.CanStop,
                    entry.CanPauseAndContinue,
                    config.StartType,
                    config.IsDelayedAutoStart,
                    config.HasTriggers,
                    config.IconPath));
            }

            if (seenServiceNames is not null)
                PruneStaleConfigs(updatedConfigs!, seenServiceNames);
        }
        finally
        {
            if (scmAddedRef)
                scmHandle.DangerousRelease();
            servicesRootKey?.Dispose();
            if (configBuffer is not null)
                ArrayPool<byte>.Shared.Return(configBuffer);
        }

        return results;
    }

    private static void PruneStaleConfigs(
        Dictionary<string, ServiceConfigSummary> updatedConfigs,
        HashSet<string> seenServiceNames)
    {
        if (updatedConfigs.Count <= seenServiceNames.Count)
            return;

        List<string> staleKeys = [];
        foreach (string key in updatedConfigs.Keys)
        {
            if (!seenServiceNames.Contains(key))
                staleKeys.Add(key);
        }

        foreach (string staleKey in staleKeys)
            updatedConfigs.Remove(staleKey);
    }

    private static unsafe void ExtractRawEntries(
        ENUM_SERVICE_STATUS_PROCESSW* entries,
        int count,
        List<RawServiceEntry> destination)
    {
        destination.EnsureCapacity(destination.Count + count);

        for (int i = 0; i < count; i++)
        {
            ENUM_SERVICE_STATUS_PROCESSW entry = entries[i];
            ReadOnlySpan<char> serviceNameSpan = entry.lpServiceName.AsSpan();
            if (serviceNameSpan.IsEmpty)
                continue;

            string serviceName = serviceNameSpan.ToString();
            ReadOnlySpan<char> displayNameSpan = entry.lpDisplayName.AsSpan();
            string displayName = displayNameSpan.IsEmpty ? serviceName : displayNameSpan.ToString();

            SERVICE_STATUS_PROCESS status = entry.ServiceStatusProcess;
            ServiceState state = MapServiceState(status.dwCurrentState);
            uint rawType = (uint)status.dwServiceType;
            ServiceKind kind = MapServiceKind(rawType, out bool isInteractive);
            bool isUserInstance = (rawType & PInvoke.SERVICE_USERSERVICE_INSTANCE) != 0;
            bool canStop = (status.dwControlsAccepted & PInvoke.SERVICE_ACCEPT_STOP) != 0;
            bool canPauseAndContinue = (status.dwControlsAccepted & PInvoke.SERVICE_ACCEPT_PAUSE_CONTINUE) != 0;

            destination.Add(new RawServiceEntry(
                serviceName,
                displayName,
                state,
                status.dwProcessId,
                kind,
                isInteractive,
                isUserInstance,
                canStop,
                canPauseAndContinue));
        }
    }

    /// <summary>
    /// Queries detailed configuration, paths, process info, and dependencies for a specific service.
    /// </summary>
    public static ServiceDetails GetServiceDetails(
        string serviceName,
        IReadOnlyDictionary<string, string>? displayNameMap = null)
    {
        string? description = null;
        string? binaryPathName = null;
        string? logOnAs = null;
        string? loadOrderGroup = null;
        uint triggerCount = 0;
        bool hasScmConfig = false;
        bool hasScmDescription = false;
        bool hasScmTriggerCount = false;
        bool isUserInstance = false;
        List<ServiceDependency> dependencies = [];
        List<ServiceDependency> dependents = [];

        using (CloseServiceHandleSafeHandle scmHandle = OpenScManager(PInvoke.SC_MANAGER_CONNECT))
        {
            CloseServiceHandleSafeHandle? serviceHandle = TryOpenService(
                scmHandle,
                serviceName,
                PInvoke.SERVICE_QUERY_CONFIG | PInvoke.SERVICE_ENUMERATE_DEPENDENTS);

            // If failed, retry without enumerating dependents
            bool canEnumerateDependents = serviceHandle is not null;
            serviceHandle ??= TryOpenService(scmHandle, serviceName, PInvoke.SERVICE_QUERY_CONFIG);

            using (serviceHandle)
            {
                if (serviceHandle is not null)
                {
                    byte[] buffer = ArrayPool<byte>.Shared.Rent(DefaultConfigBufferBytes);
                    try
                    {
                        if (TryQueryServiceConfig(serviceHandle, ref buffer, true, displayNameMap, out ParsedServiceConfig config))
                        {
                            hasScmConfig = true;
                            binaryPathName = config.BinaryPathName;
                            logOnAs = config.LogOnAs;
                            loadOrderGroup = config.LoadOrderGroup;
                            dependencies = config.Dependencies ?? [];
                            isUserInstance = config.IsUserInstance;
                        }

                        hasScmDescription = TryQueryDescriptionFromScm(serviceHandle, ref buffer, out description);
                        hasScmTriggerCount = TryQueryTriggerCountFromScm(serviceHandle, ref buffer, out triggerCount);

                        if (canEnumerateDependents)
                            dependents = QueryDependents(serviceHandle, ref buffer);
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                    }
                }
            }
        }

        // Fallback to registry for fields blocked by protected/PPL service ACLs
        using RegistryKey? servicesRootKey = TryOpenSubKey(Registry.LocalMachine, ServicesRegistryPath);
        using RegistryKey? serviceKey = TryOpenSubKey(servicesRootKey, serviceName);
        bool hasServiceType = hasScmConfig;
        if (!hasScmConfig && ReadIntValue(serviceKey, "Type") is int rawType)
        {
            hasServiceType = true;
            isUserInstance = ((uint)rawType & PInvoke.SERVICE_USERSERVICE_INSTANCE) != 0;
        }

        using RegistryKey? templateKey = OpenUserInstanceTemplateKey(
            servicesRootKey, serviceName, hasServiceType, ref isUserInstance);

        if (serviceKey is not null || templateKey is not null)
        {
            if (!hasScmConfig)
            {
                binaryPathName = ReadImagePathFromRegistry(serviceKey) ?? ReadImagePathFromRegistry(templateKey);
                logOnAs = ReadStringValue(serviceKey, "ObjectName") ?? ReadStringValue(templateKey, "ObjectName");
                loadOrderGroup = ReadStringValue(serviceKey, "Group") ?? ReadStringValue(templateKey, "Group");

                dependencies = serviceKey is not null
                    ? ReadDependenciesFromRegistry(serviceKey, displayNameMap)
                    : [];
                if (dependencies.Count == 0 && templateKey is not null)
                    dependencies = ReadDependenciesFromRegistry(templateKey, displayNameMap);
            }

            if (!hasScmDescription)
                description = ReadDescriptionFromRegistry(serviceKey) ?? ReadDescriptionFromRegistry(templateKey);
            else if (description is null && templateKey is not null)
                description = ReadDescriptionFromRegistry(templateKey);
        }

        if (!hasScmTriggerCount)
            triggerCount = ReadTriggerCountFromRegistry(serviceKey, templateKey);

        string? executablePath = ExtractExecutablePath(binaryPathName);
        string? serviceDllPath = ReadServiceDllPath(servicesRootKey, serviceKey, templateKey, serviceName, isUserInstance);

        return new ServiceDetails(
            serviceName,
            description,
            binaryPathName,
            executablePath,
            serviceDllPath,
            logOnAs,
            loadOrderGroup,
            triggerCount,
            dependencies,
            dependents);
    }

    /// <summary>
    /// Queries the current state of a single service without enumerating all services.
    /// </summary>
    public static ServiceState? GetServiceState(string serviceName)
    {
        using CloseServiceHandleSafeHandle scmHandle = OpenScManager(PInvoke.SC_MANAGER_CONNECT);
        using CloseServiceHandleSafeHandle? serviceHandle = TryOpenService(
            scmHandle,
            serviceName,
            PInvoke.SERVICE_QUERY_STATUS);

        if (serviceHandle is null)
            return null;

        if (!PInvoke.QueryServiceStatus(serviceHandle, out SERVICE_STATUS status))
            return null;

        return MapServiceState(status.dwCurrentState);
    }

    /// <summary>
    /// Polls the service state asynchronously until it reaches <paramref name="targetState"/> or times out.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"></exception>
    public static async Task<bool> WaitForStateAsync(
        string serviceName,
        ServiceState targetState,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(timeout));

        CloseServiceHandleSafeHandle? serviceHandle;
        using (CloseServiceHandleSafeHandle scmHandle = OpenScManager(PInvoke.SC_MANAGER_CONNECT))
        {
            serviceHandle = TryOpenService(scmHandle, serviceName, PInvoke.SERVICE_QUERY_STATUS);
        }

        if (serviceHandle is null)
            return false;

        using (serviceHandle)
        {
            bool hasTimeout = timeout != Timeout.InfiniteTimeSpan;
            long startTimestamp = Stopwatch.GetTimestamp();
            bool sawPending = false;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!PInvoke.QueryServiceStatus(serviceHandle, out SERVICE_STATUS status))
                    return false;

                ServiceState current = MapServiceState(status.dwCurrentState);
                if (current == targetState)
                    return true;

                if (current.IsPendingForTarget(targetState))
                    sawPending = true;
                else if (sawPending)
                    return false;

                TimeSpan delay = TimeSpan.FromMilliseconds(150);
                if (hasTimeout)
                {
                    TimeSpan remaining = timeout - Stopwatch.GetElapsedTime(startTimestamp);
                    if (remaining <= TimeSpan.Zero)
                        return false;

                    if (remaining < delay)
                        delay = remaining;
                }

                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Extracts the clean, expanded executable path from a service's BinaryPathName / ImagePath string.
    /// </summary>
    internal static string? ExtractExecutablePath(ReadOnlySpan<char> path)
    {
        path = UnquoteAndNormalizePath(path, out bool surroundedByQuotes);
        if (path.IsEmpty)
            return null;
        if (surroundedByQuotes)
            return path.ToString();

        // Handle unquoted paths that may contain spaces before arguments (e.g. C:\Program Files\App\svc.exe -run)
        int searchStart = 0;
        while (searchStart < path.Length)
        {
            int dotOffset = path[searchStart..].IndexOf('.');
            if (dotOffset < 0)
                break;

            int dotIndex = searchStart + dotOffset;
            int endIndex = dotIndex + 4;
            if (endIndex <= path.Length
                && (endIndex == path.Length || char.IsWhiteSpace(path[endIndex])))
            {
                ReadOnlySpan<char> ext = path[dotIndex..endIndex];
                if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".sys", StringComparison.OrdinalIgnoreCase))
                {
                    return path[..endIndex].ToString();
                }
            }

            searchStart = dotIndex + 1;
        }

        int firstWhitespace = path.IndexOfAny(' ', '\t');
        return firstWhitespace > 0 ? path[..firstWhitespace].ToString() : path.ToString();
    }

    /// <summary>
    /// Normalizes and expands environment variables and system prefixes in a service's ServiceDll path.
    /// </summary>
    internal static string? NormalizeServiceDllPath(ReadOnlySpan<char> path)
    {
        path = UnquoteAndNormalizePath(path, out _);
        return path.IsEmpty ? null : path.ToString();
    }

    private static ReadOnlySpan<char> UnquoteAndNormalizePath(ReadOnlySpan<char> path, out bool surroundedByQuotes)
    {
        surroundedByQuotes = false;
        path = path.Trim();
        if (path.IsEmpty)
            return default;

        if (path.StartsWith('"'))
        {
            path = path[1..];
            int closingQuote = path.IndexOf('"');
            if (closingQuote >= 0)
            {
                path = path[..closingQuote].Trim();
                surroundedByQuotes = true;
            }
        }

        if (path.StartsWith(@"\??\UNC\", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            path = string.Concat(@"\\", path[8..]).AsSpan();
        }
        else if (path.StartsWith(@"\??\", StringComparison.Ordinal)
            || path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            path = path[4..];
        }

        if (path.IndexOf('%') >= 0)
            path = Environment.ExpandEnvironmentVariables(path.ToString()).AsSpan().Trim();

        if (path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
            path = Path.Join(WindowsDirectory, path[@"\SystemRoot\".Length..]).AsSpan().Trim();
        else if (path.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase))
            path = Path.Join(WindowsDirectory, path).AsSpan().Trim();

        return path;
    }

    /// <summary>
    /// Parses a double-null-terminated Win32 service dependency multi-string.
    /// </summary>
    internal static List<ServiceDependency> ParseDependencies(
        ReadOnlySpan<char> multiString,
        IReadOnlyDictionary<string, string>? displayNameMap = null)
    {
        List<ServiceDependency> result = [];

        foreach (Range range in multiString.Split('\0'))
        {
            ReadOnlySpan<char> entry = multiString[range];
            if (entry.IsEmpty)
                break;

            AddDependencyEntry(result, entry, forceGroup: false, displayNameMap);
        }

        return result;
    }

    private static void AddDependencyEntry(
        List<ServiceDependency> result,
        ReadOnlySpan<char> entry,
        bool forceGroup,
        IReadOnlyDictionary<string, string>? displayNameMap)
    {
        if (entry.IsEmpty)
            return;

        bool isGroup = forceGroup || entry[0] == '+'; // SC_GROUP_IDENTIFIER
        if (entry[0] == '+')
            entry = entry[1..];

        if (isGroup)
        {
            if (!entry.IsWhiteSpace())
            {
                string groupName = entry.ToString();
                result.Add(new ServiceDependency(groupName, groupName, IsGroup: true));
            }
        }
        else
        {
            string svcName = entry.ToString();
            string displayName = displayNameMap is not null && displayNameMap.TryGetValue(svcName, out string? mapped)
                ? mapped
                : svcName;
            result.Add(new ServiceDependency(svcName, displayName, IsGroup: false));
        }
    }

    private static CloseServiceHandleSafeHandle OpenScManager(uint desiredAccess)
    {
        CloseServiceHandleSafeHandle handle = PInvoke.OpenSCManager(null, null, desiredAccess);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new Win32Exception(error);
        }

        return handle;
    }

    private static CloseServiceHandleSafeHandle? TryOpenService(
        CloseServiceHandleSafeHandle scmHandle,
        string serviceName,
        uint desiredAccess)
    {
        CloseServiceHandleSafeHandle handle = PInvoke.OpenService(scmHandle, serviceName, desiredAccess);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        return handle;
    }

    private static unsafe ServiceConfigSummary QueryConfigSummary(
        SC_HANDLE scmHandle,
        string serviceName,
        bool isUserInstance,
        RegistryKey? servicesRootKey,
        ref byte[] configBuffer)
    {
        SC_HANDLE serviceHandle;
        fixed (char* serviceNamePtr = serviceName)
        {
            serviceHandle = PInvoke.OpenService(scmHandle, serviceNamePtr, PInvoke.SERVICE_QUERY_CONFIG);
        }

        if (serviceHandle.IsNull)
            return ReadConfigSummaryFromRegistry(servicesRootKey, serviceName, isUserInstance);

        try
        {
            if (!TryQueryServiceConfig(serviceHandle, ref configBuffer, false, null, out ParsedServiceConfig config))
                return ReadConfigSummaryFromRegistry(servicesRootKey, serviceName, isUserInstance);

            bool isDelayed = config.StartType == ServiceStartType.Automatic && QueryDelayedAutoStartFromScm(serviceHandle);
            bool hasTriggers = QueryHasTriggersFromScm(serviceHandle);
            string? iconPath = ResolveIconPath(
                config.BinaryPathName,
                servicesRootKey,
                serviceKey: null,
                templateKey: null,
                serviceName,
                isUserInstance);

            return new ServiceConfigSummary(config.StartType, isDelayed, hasTriggers, iconPath);
        }
        finally
        {
            PInvoke.CloseServiceHandle(serviceHandle);
        }
    }

    private static unsafe bool TryQueryServiceConfig(
        CloseServiceHandleSafeHandle serviceHandle,
        ref byte[] buffer,
        bool includeDetails,
        IReadOnlyDictionary<string, string>? displayNameMap,
        out ParsedServiceConfig result)
    {
        bool addedRef = false;
        try
        {
            serviceHandle.DangerousAddRef(ref addedRef);
            return TryQueryServiceConfig(
                (SC_HANDLE)serviceHandle.DangerousGetHandle(),
                ref buffer,
                includeDetails,
                displayNameMap,
                out result);
        }
        finally
        {
            if (addedRef)
                serviceHandle.DangerousRelease();
        }
    }

    private static unsafe bool TryQueryServiceConfig(
       SC_HANDLE serviceHandle,
       ref byte[] buffer,
       bool includeDetails,
       IReadOnlyDictionary<string, string>? displayNameMap,
       out ParsedServiceConfig result)
    {
        result = default;

        while (true)
        {
            uint bytesNeeded = 0;
            WIN32_ERROR error;

            fixed (byte* bufferPtr = buffer)
            {
                QUERY_SERVICE_CONFIGW* ptr = (QUERY_SERVICE_CONFIGW*)bufferPtr;
                if (PInvoke.QueryServiceConfig(serviceHandle, ptr, (uint)buffer.Length, &bytesNeeded))
                {
                    int validLength = GetValidBufferLength(bytesNeeded, buffer.Length);
                    ReadOnlySpan<char> depsSpan = includeDetails
                        ? SliceFromBuffer(bufferPtr, validLength, ptr->lpDependencies.Value)
                        : default;

                    result = new ParsedServiceConfig(
                        MapStartType(ptr->dwStartType),
                        NormalizeNullOrEmpty(ptr->lpBinaryPathName.AsSpan()),
                        includeDetails ? NormalizeNullOrEmpty(ptr->lpServiceStartName.AsSpan()) : null,
                        includeDetails ? NormalizeNullOrEmpty(ptr->lpLoadOrderGroup.AsSpan()) : null,
                        !depsSpan.IsEmpty ? ParseDependencies(depsSpan, displayNameMap) : null,
                        ((uint)ptr->dwServiceType & PInvoke.SERVICE_USERSERVICE_INSTANCE) != 0);
                    return true;
                }

                error = (WIN32_ERROR)Marshal.GetLastPInvokeError();
            }

            if (error == WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER && bytesNeeded > buffer.Length)
            {
                GrowPooledBuffer(ref buffer, bytesNeeded);
                continue;
            }

            return false;
        }
    }

    private static unsafe bool QueryDelayedAutoStartFromScm(SC_HANDLE serviceHandle)
    {
        SERVICE_DELAYED_AUTO_START_INFO info = default;
        uint bytesNeeded;
        if (PInvoke.QueryServiceConfig2W(
            serviceHandle,
            SERVICE_CONFIG.SERVICE_CONFIG_DELAYED_AUTO_START_INFO,
            (byte*)&info,
            (uint)sizeof(SERVICE_DELAYED_AUTO_START_INFO),
            &bytesNeeded))
        {
            return info.fDelayedAutostart;
        }

        return false;
    }

    private delegate TResult Config2Reader<out TResult>(ReadOnlySpan<byte> buffer);
    private static unsafe bool TryQueryServiceConfig2<TResult>(
        CloseServiceHandleSafeHandle serviceHandle,
        SERVICE_CONFIG infoLevel,
        ref byte[] buffer,
        Config2Reader<TResult> reader,
        out TResult? result)
    {
        result = default;

        while (true)
        {
            uint bytesNeeded = 0;
            WIN32_ERROR error;

            fixed (byte* bufferPtr = buffer)
            {
                if (PInvoke.QueryServiceConfig2W(
                    serviceHandle,
                    infoLevel,
                    bufferPtr,
                    (uint)buffer.Length,
                    out bytesNeeded))
                {
                    // Keep buffer pinned while reader runs: structs like SERVICE_DESCRIPTIONW
                    // contain interior pointers (lpDescription) pointing back into this buffer.
                    int validLength = GetValidBufferLength(bytesNeeded, buffer.Length);
                    result = reader(buffer.AsSpan(0, validLength));
                    return true;
                }

                error = (WIN32_ERROR)Marshal.GetLastPInvokeError();
            }

            if (error == WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER && bytesNeeded > buffer.Length)
            {
                GrowPooledBuffer(ref buffer, bytesNeeded);
                continue;
            }

            return false;
        }
    }

    private static int GetValidBufferLength(uint bytesNeeded, int bufferLength) =>
        bytesNeeded > 0 ? (int)Math.Min(bytesNeeded, (uint)bufferLength) : bufferLength;

    private static unsafe bool QueryHasTriggersFromScm(SC_HANDLE serviceHandle)
    {
        SERVICE_TRIGGER_INFO info = default;
        uint bytesNeeded;
        if (PInvoke.QueryServiceConfig2W(
            serviceHandle,
            SERVICE_CONFIG.SERVICE_CONFIG_TRIGGER_INFO,
            (byte*)&info,
            (uint)sizeof(SERVICE_TRIGGER_INFO),
            &bytesNeeded))
        {
            return info.cTriggers > 0;
        }

        return (WIN32_ERROR)Marshal.GetLastPInvokeError() == WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER
            && bytesNeeded > sizeof(SERVICE_TRIGGER_INFO);
    }

    private static bool TryQueryTriggerCountFromScm(
        CloseServiceHandleSafeHandle serviceHandle,
        ref byte[] buffer,
        out uint triggerCount) =>
        TryQueryServiceConfig2(
            serviceHandle,
            SERVICE_CONFIG.SERVICE_CONFIG_TRIGGER_INFO,
            ref buffer,
            static buf => buf.Length >= Unsafe.SizeOf<SERVICE_TRIGGER_INFO>()
                ? MemoryMarshal.AsRef<SERVICE_TRIGGER_INFO>(buf).cTriggers
                : 0u,
            out triggerCount);

    private static bool TryQueryDescriptionFromScm(
        CloseServiceHandleSafeHandle serviceHandle,
        ref byte[] buffer,
        out string? description)
    {
        if (!TryQueryServiceConfig2(
            serviceHandle,
            SERVICE_CONFIG.SERVICE_CONFIG_DESCRIPTION,
            ref buffer,
            static buf => buf.Length >= Unsafe.SizeOf<SERVICE_DESCRIPTIONW>()
                ? NormalizeNullOrEmpty(MemoryMarshal.AsRef<SERVICE_DESCRIPTIONW>(buf).lpDescription.AsSpan())
                : null,
            out string? rawDescription))
        {
            description = null;
            return false;
        }

        description = ResolveIndirectString(rawDescription);
        return true;
    }

    private static unsafe List<ServiceDependency> QueryDependents(
        CloseServiceHandleSafeHandle serviceHandle,
        ref byte[] buffer)
    {
        while (true)
        {
            uint bytesNeeded = 0;
            uint servicesReturned = 0;

            fixed (byte* bufferPtr = buffer)
            {
                ENUM_SERVICE_STATUSW* ptr = (ENUM_SERVICE_STATUSW*)bufferPtr;
                if (PInvoke.EnumDependentServices(
                    serviceHandle,
                    ENUM_SERVICE_STATE.SERVICE_STATE_ALL,
                    ptr,
                    (uint)buffer.Length,
                    out bytesNeeded,
                    out servicesReturned))
                {
                    List<ServiceDependency> dependents = [with((int)servicesReturned)];
                    for (int i = 0; i < (int)servicesReturned; i++)
                    {
                        ReadOnlySpan<char> name = ptr[i].lpServiceName.AsSpan();
                        if (name.IsEmpty)
                            continue;

                        string svcName = name.ToString();
                        ReadOnlySpan<char> displayNameSpan = ptr[i].lpDisplayName.AsSpan();
                        string displayName = displayNameSpan.IsEmpty ? svcName : displayNameSpan.ToString();

                        dependents.Add(new ServiceDependency(svcName, displayName, IsGroup: false));
                    }

                    return dependents;
                }
            }

            if ((WIN32_ERROR)Marshal.GetLastPInvokeError() == WIN32_ERROR.ERROR_MORE_DATA
                && bytesNeeded > buffer.Length)
            {
                GrowPooledBuffer(ref buffer, bytesNeeded);
                continue;
            }

            return [];
        }
    }

    private static void GrowPooledBuffer(ref byte[] buffer, uint bytesNeeded)
    {
        byte[] largerBuffer = ArrayPool<byte>.Shared.Rent(checked((int)bytesNeeded));
        ArrayPool<byte>.Shared.Return(buffer);
        buffer = largerBuffer;
    }

    private static ServiceConfigSummary ReadConfigSummaryFromRegistry(
        RegistryKey? servicesRootKey,
        string serviceName,
        bool isUserInstance)
    {
        try
        {
            using RegistryKey? serviceKey = TryOpenSubKey(servicesRootKey, serviceName);
            using RegistryKey? templateKey = isUserInstance
                ? TryOpenTemplateServiceKey(servicesRootKey, serviceName)
                : null;

            if (serviceKey is null && templateKey is null)
                return new ServiceConfigSummary(ServiceStartType.Unknown, false, false);

            ServiceStartType startType = (ReadIntValue(serviceKey, "Start") ?? ReadIntValue(templateKey, "Start")) is int startInt
                ? MapStartType((SERVICE_START_TYPE)startInt)
                : ServiceStartType.Unknown;

            bool isDelayed = startType == ServiceStartType.Automatic
                && (ReadIntValue(serviceKey, "DelayedAutostart") ?? ReadIntValue(templateKey, "DelayedAutostart")) is int delayedInt
                && delayedInt != 0;

            bool hasTriggers = ReadTriggerCountFromRegistry(serviceKey, templateKey) > 0;

            string? binaryPathName = ReadImagePathFromRegistry(serviceKey) ?? ReadImagePathFromRegistry(templateKey);
            string? iconPath = ResolveIconPath(binaryPathName, servicesRootKey, serviceKey, templateKey, serviceName, isUserInstance);

            return new ServiceConfigSummary(startType, isDelayed, hasTriggers, iconPath);
        }
        catch
        {
            return new ServiceConfigSummary(ServiceStartType.Unknown, false, false);
        }
    }

    private static string? ResolveIconPath(
        string? binaryPathName,
        RegistryKey? servicesRootKey,
        RegistryKey? serviceKey,
        RegistryKey? templateKey,
        string serviceName,
        bool allowTemplateFallback)
    {
        string? executablePath = ExtractExecutablePath(binaryPathName);
        if (!string.IsNullOrEmpty(executablePath) && !IsSvchostExecutable(executablePath))
            return executablePath;

        string? fallbackDll = ReadServiceDllPath(servicesRootKey, serviceKey, templateKey, serviceName, allowTemplateFallback);
        return !string.IsNullOrEmpty(fallbackDll) ? fallbackDll : null;
    }

    internal static bool IsSvchostExecutable(string? executablePath) =>
        !string.IsNullOrEmpty(executablePath)
        && Path.GetFileName(executablePath.AsSpan()).Equals("svchost.exe", StringComparison.OrdinalIgnoreCase);

    private static RegistryKey? OpenUserInstanceTemplateKey(
        RegistryKey? servicesRootKey,
        string serviceName,
        bool hasServiceType,
        ref bool isUserInstance)
    {
        if (isUserInstance)
            return TryOpenTemplateServiceKey(servicesRootKey, serviceName);

        if (!hasServiceType)
        {
            RegistryKey? candidate = TryOpenTemplateServiceKey(servicesRootKey, serviceName);
            if (ReadIntValue(candidate, "Type") is int templateType
                && ((uint)templateType & PInvoke.SERVICE_USER_SERVICE) != 0)
            {
                isUserInstance = true;
                return candidate;
            }

            candidate?.Dispose();
        }

        return null;
    }

    private static RegistryKey? TryOpenTemplateServiceKey(RegistryKey? servicesRootKey, string serviceName)
    {
        int underscore = serviceName.LastIndexOf('_');
        return underscore > 0
            ? TryOpenSubKey(servicesRootKey, serviceName[..underscore])
            : null;
    }

    private static string? ReadImagePathFromRegistry(RegistryKey? key)
    {
        if (key is null)
            return null;

        try
        {
            return NormalizeNullOrEmpty(
                key.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadStringValue(RegistryKey? key, string valueName)
    {
        if (key is null)
            return null;

        try
        {
            return NormalizeNullOrEmpty(key.GetValue(valueName) as string);
        }
        catch
        {
            return null;
        }
    }

    private static int? ReadIntValue(RegistryKey? key, string valueName)
    {
        if (key is null)
            return null;

        try
        {
            return key.GetValue(valueName) is int value ? value : null;
        }
        catch
        {
            return null;
        }
    }

    private static RegistryKey? TryOpenSubKey(RegistryKey? parentKey, string subKeyPath)
    {
        if (parentKey is null)
            return null;

        try
        {
            return parentKey.OpenSubKey(subKeyPath, writable: false);
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadDescriptionFromRegistry(RegistryKey? serviceKey)
    {
        if (serviceKey is null)
            return null;

        try
        {
            if (serviceKey.GetValue("Description") is not string raw || string.IsNullOrWhiteSpace(raw))
                return null;

            return ResolveIndirectString(raw);
        }
        catch
        {
            return null;
        }
    }

    private static uint ReadTriggerCountFromRegistry(
        RegistryKey? serviceKey,
        RegistryKey? templateKey)
    {
        uint count = ReadTriggerCountFromSubKey(serviceKey, "TriggerInfo");
        if (count > 0 || templateKey is null)
            return count;

        return ReadTriggerCountFromSubKey(templateKey, "TriggerInfo");
    }

    private static uint ReadTriggerCountFromSubKey(RegistryKey? parentKey, string subKeyPath)
    {
        if (parentKey is null)
            return 0u;

        try
        {
            using RegistryKey? triggerKey = parentKey.OpenSubKey(subKeyPath, writable: false);
            return triggerKey is not null ? (uint)Math.Max(0, triggerKey.SubKeyCount) : 0u;
        }
        catch
        {
            return 0u;
        }
    }

    private static List<ServiceDependency> ReadDependenciesFromRegistry(
        RegistryKey serviceKey,
        IReadOnlyDictionary<string, string>? displayNameMap)
    {
        List<ServiceDependency> result = [];
        try
        {
            if (serviceKey.GetValue("DependOnService") is string[] services)
            {
                foreach (string entry in services)
                {
                    if (!string.IsNullOrWhiteSpace(entry))
                        AddDependencyEntry(result, entry, forceGroup: false, displayNameMap);
                }
            }

            if (serviceKey.GetValue("DependOnGroup") is string[] groups)
            {
                foreach (string entry in groups)
                {
                    if (!string.IsNullOrWhiteSpace(entry))
                        AddDependencyEntry(result, entry, forceGroup: true, displayNameMap);
                }
            }
        }
        catch
        {
            // Best-effort registry fallback
        }

        return result;
    }

    private static string? ResolveIndirectString(string? value)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value))
            return null;
        if (value[0] != '@')
            return value;

        string? resolved = ShellHelper.LoadIndirectString(value);
        return string.IsNullOrWhiteSpace(resolved) ? null : resolved;
    }

    private static string? ReadServiceDllPath(
        RegistryKey? servicesRootKey,
        RegistryKey? serviceKey,
        RegistryKey? templateKey,
        string serviceName,
        bool allowTemplateFallback)
    {
        string? dll = serviceKey is not null
            ? ReadServiceDllFromSubKey(serviceKey, "Parameters")
            : ReadServiceDllFromSubKey(servicesRootKey, $@"{serviceName}\Parameters");

        if (dll is not null || !allowTemplateFallback)
            return dll;

        if (templateKey is not null)
            return ReadServiceDllFromSubKey(templateKey, "Parameters");

        int underscore = serviceName.LastIndexOf('_');
        if (underscore > 0)
            return ReadServiceDllFromSubKey(servicesRootKey, $@"{serviceName.AsSpan(0, underscore)}\Parameters");

        return null;
    }

    private static string? ReadServiceDllFromSubKey(RegistryKey? parentKey, string parametersSubKey)
    {
        if (parentKey is null)
            return null;

        try
        {
            using RegistryKey? parametersKey = parentKey.OpenSubKey(parametersSubKey, writable: false);
            return parametersKey?.GetValue("ServiceDll") is string raw
                ? NormalizeServiceDllPath(raw)
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static unsafe ReadOnlySpan<char> SliceFromBuffer(
        byte* bufferStart,
        int bufferLength,
        char* fieldPtr)
    {
        if (fieldPtr is null)
            return default;

        nuint offset = (nuint)((byte*)fieldPtr - bufferStart);
        if (offset >= (nuint)bufferLength)
            return default;

        int maxChars = (int)(((nuint)bufferLength - offset) / sizeof(char));
        if (maxChars == 0 || *fieldPtr == '\0')
            return default;

        return new ReadOnlySpan<char>(fieldPtr, maxChars);
    }

    private static string? NormalizeNullOrEmpty(ReadOnlySpan<char> value)
    {
        value = value.Trim();
        return value.IsEmpty ? null : value.ToString();
    }

    private static ServiceState MapServiceState(SERVICE_STATUS_CURRENT_STATE state) => state switch
    {
        SERVICE_STATUS_CURRENT_STATE.SERVICE_STOPPED => ServiceState.Stopped,
        SERVICE_STATUS_CURRENT_STATE.SERVICE_START_PENDING => ServiceState.StartPending,
        SERVICE_STATUS_CURRENT_STATE.SERVICE_STOP_PENDING => ServiceState.StopPending,
        SERVICE_STATUS_CURRENT_STATE.SERVICE_RUNNING => ServiceState.Running,
        SERVICE_STATUS_CURRENT_STATE.SERVICE_CONTINUE_PENDING => ServiceState.ContinuePending,
        SERVICE_STATUS_CURRENT_STATE.SERVICE_PAUSE_PENDING => ServiceState.PausePending,
        SERVICE_STATUS_CURRENT_STATE.SERVICE_PAUSED => ServiceState.Paused,
        _ => ServiceState.Unknown
    };

    private static ServiceStartType MapStartType(SERVICE_START_TYPE startType) => startType switch
    {
        SERVICE_START_TYPE.SERVICE_BOOT_START => ServiceStartType.Boot,
        SERVICE_START_TYPE.SERVICE_SYSTEM_START => ServiceStartType.System,
        SERVICE_START_TYPE.SERVICE_AUTO_START => ServiceStartType.Automatic,
        SERVICE_START_TYPE.SERVICE_DEMAND_START => ServiceStartType.Manual,
        SERVICE_START_TYPE.SERVICE_DISABLED => ServiceStartType.Disabled,
        _ => ServiceStartType.Unknown
    };

    private static ServiceKind MapServiceKind(uint rawType, out bool isInteractive)
    {
        isInteractive = (rawType & PInvoke.SERVICE_INTERACTIVE_PROCESS) != 0;

        bool isUser = (rawType & (PInvoke.SERVICE_USER_SERVICE | PInvoke.SERVICE_USERSERVICE_INSTANCE)) != 0;
        bool isOwn = (rawType & (uint)ENUM_SERVICE_TYPE.SERVICE_WIN32_OWN_PROCESS) != 0;
        bool isShare = (rawType & (uint)ENUM_SERVICE_TYPE.SERVICE_WIN32_SHARE_PROCESS) != 0;

        if (isUser)
            return isShare ? ServiceKind.UserShareProcess : ServiceKind.UserOwnProcess;
        if (isOwn)
            return ServiceKind.Win32OwnProcess;
        if (isShare)
            return ServiceKind.Win32ShareProcess;
        if ((rawType & (uint)ENUM_SERVICE_TYPE.SERVICE_KERNEL_DRIVER) != 0)
            return ServiceKind.KernelDriver;
        if ((rawType & (uint)ENUM_SERVICE_TYPE.SERVICE_FILE_SYSTEM_DRIVER) != 0)
            return ServiceKind.FileSystemDriver;

        return ServiceKind.Unknown;
    }
}

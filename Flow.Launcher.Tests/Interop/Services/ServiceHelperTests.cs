using Flow.Launcher.Interop.Services;

namespace Flow.Launcher.Tests.Interop.Services;

public class ServiceHelperTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("\"\"", null)]
    [InlineData("\"C:\\Program Files\\My App\\svc.exe\" -k netsvcs", "C:\\Program Files\\My App\\svc.exe")]
    [InlineData("C:\\Windows\\System32\\svchost.exe -k LocalService -p", "C:\\Windows\\System32\\svchost.exe")]
    [InlineData("C:\\Program Files\\Vendor\\Service Host.exe --arg value", "C:\\Program Files\\Vendor\\Service Host.exe")]
    [InlineData("\\??\\C:\\Windows\\System32\\drivers\\example.sys", "C:\\Windows\\System32\\drivers\\example.sys")]
    [InlineData("\\\\?\\C:\\Program Files\\My App\\svc.exe -run", "C:\\Program Files\\My App\\svc.exe")]
    [InlineData("\"\\\\?\\C:\\Windows\\System32\\svc.exe\" -arg", "C:\\Windows\\System32\\svc.exe")]
    [InlineData("\\\\?\\UNC\\server\\share\\svc.exe -run", "\\\\server\\share\\svc.exe")]
    [InlineData("\\??\\UNC\\server\\share\\svc.exe -run", "\\\\server\\share\\svc.exe")]
    [InlineData("\"\\\\?\\UNC\\server\\share\\My App\\svc.exe\" -arg", "\\\\server\\share\\My App\\svc.exe")]
    [InlineData("C:\\Windows\\System32\\custom.dll -run", "C:\\Windows\\System32\\custom.dll")]
    [InlineData("C:\\App\\host.dll --target tool.exe", "C:\\App\\host.dll")]
    [InlineData("\"\\SystemRoot\\System32\\foo.exe\" -arg", "C:\\Windows\\System32\\foo.exe")]
    [InlineData("\"C:\\Program Files\\App\\svc.exe\" --fmt \"%Y%m%d\"", "C:\\Program Files\\App\\svc.exe")]
    [InlineData("C:\\Program Files\\Acme - Core\\svc.exe -run", "C:\\Program Files\\Acme - Core\\svc.exe")]
    public void ExtractExecutablePath_ParsesExpectedExecutable(string? input, string? expected)
    {
        string? actual = ServiceHelper.ExtractExecutablePath(input);
        Assert.Equal(expected, actual, ignoreCase: true);
    }

    [Fact]
    public void ExtractExecutablePath_ExpandsSystemRootAndEnvironmentVariables()
    {
        string expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32",
            "svchost.exe");

        string? fromSystemRoot = ServiceHelper.ExtractExecutablePath(@"\SystemRoot\System32\svchost.exe -k rpcss");
        string? fromEnvVar = ServiceHelper.ExtractExecutablePath(@"%SystemRoot%\System32\svchost.exe -k rpcss");
        string? fromRelativeSystem32 = ServiceHelper.ExtractExecutablePath(@"System32\svchost.exe -k rpcss");
        string? fromQuotedSystem32 = ServiceHelper.ExtractExecutablePath(@"""system32\svchost.exe"" -k rpcss");

        Assert.Equal(expected, fromSystemRoot, ignoreCase: true);
        Assert.Equal(expected, fromEnvVar, ignoreCase: true);
        Assert.Equal(expected, fromRelativeSystem32, ignoreCase: true);
        Assert.Equal(expected, fromQuotedSystem32, ignoreCase: true);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("\"\"", null)]
    [InlineData("  C:\\Windows\\System32\\svc.dll  ", "C:\\Windows\\System32\\svc.dll")]
    [InlineData("\"C:\\Program Files\\My App\\svc.dll\"", "C:\\Program Files\\My App\\svc.dll")]
    [InlineData("C:\\Program Files\\My App\\svc.dll", "C:\\Program Files\\My App\\svc.dll")]
    [InlineData("C:\\Program Files\\My App\\module", "C:\\Program Files\\My App\\module")]
    [InlineData("\\??\\C:\\Windows\\System32\\svc.dll", "C:\\Windows\\System32\\svc.dll")]
    [InlineData("\\\\?\\UNC\\server\\share\\My App\\svc.dll", "\\\\server\\share\\My App\\svc.dll")]
    public void NormalizeServiceDllPath_NormalizesExpectedPaths(string? input, string? expected)
    {
        string? actual = ServiceHelper.NormalizeServiceDllPath(input);
        Assert.Equal(expected, actual, ignoreCase: true);
    }

    [Fact]
    public void NormalizeServiceDllPath_ExpandsSystemRootAndEnvironmentVariables()
    {
        string expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32",
            "wevtsvc.dll");

        string? fromSystemRoot = ServiceHelper.NormalizeServiceDllPath(@"\SystemRoot\System32\wevtsvc.dll");
        string? fromQuotedSystemRoot = ServiceHelper.NormalizeServiceDllPath(@"  ""\SystemRoot\System32\wevtsvc.dll""  ");
        string? fromEnvVar = ServiceHelper.NormalizeServiceDllPath(@"  %SystemRoot%\System32\wevtsvc.dll  ");
        string? fromRelativeSystem32 = ServiceHelper.NormalizeServiceDllPath(@"System32\wevtsvc.dll");

        Assert.Equal(expected, fromSystemRoot, ignoreCase: true);
        Assert.Equal(expected, fromQuotedSystemRoot, ignoreCase: true);
        Assert.Equal(expected, fromEnvVar, ignoreCase: true);
        Assert.Equal(expected, fromRelativeSystem32, ignoreCase: true);
    }

    [Fact]
    public void ParseDependencies_HandlesServicesAndGroupsAndDisplayNames()
    {
        Dictionary<string, string> map = new(StringComparer.OrdinalIgnoreCase)
        {
            ["RpcSs"] = "Remote Procedure Call (RPC)"
        };

        List<ServiceDependency> empty = ServiceHelper.ParseDependencies("\0\0".AsSpan(), map);
        Assert.Empty(empty);

        List<ServiceDependency> deps = ServiceHelper.ParseDependencies("RpcSs\0EventLog\0+TDI\0\0".AsSpan(), map);
        Assert.Equal(3, deps.Count);

        Assert.Equal(new ServiceDependency("RpcSs", "Remote Procedure Call (RPC)", IsGroup: false), deps[0]);
        Assert.Equal(new ServiceDependency("EventLog", "EventLog", IsGroup: false), deps[1]);
        Assert.Equal(new ServiceDependency("TDI", "TDI", IsGroup: true), deps[2]);
    }

    [Theory]
    [InlineData(ServiceState.Stopped, "Stopped")]
    [InlineData(ServiceState.StartPending, "Starting")]
    [InlineData(ServiceState.StopPending, "Stopping")]
    [InlineData(ServiceState.Running, "Running")]
    [InlineData(ServiceState.ContinuePending, "Resuming")]
    [InlineData(ServiceState.PausePending, "Pausing")]
    [InlineData(ServiceState.Paused, "Paused")]
    [InlineData(ServiceState.Unknown, "Unknown")]
    public void ServiceInfo_FormattedState_MatchesExpected(ServiceState state, string expected)
    {
        ServiceInfo svc = CreateServiceInfo(state: state);
        Assert.Equal(expected, svc.FormattedState);
    }

    [Theory]
    [InlineData(ServiceStartType.Automatic, false, false, "Automatic")]
    [InlineData(ServiceStartType.Automatic, true, false, "Automatic (Delayed Start)")]
    [InlineData(ServiceStartType.Automatic, false, true, "Automatic (Trigger Start)")]
    [InlineData(ServiceStartType.Automatic, true, true, "Automatic (Delayed, Trigger Start)")]
    [InlineData(ServiceStartType.Manual, false, false, "Manual")]
    [InlineData(ServiceStartType.Manual, false, true, "Manual (Trigger Start)")]
    [InlineData(ServiceStartType.Disabled, false, false, "Disabled")]
    [InlineData(ServiceStartType.Boot, false, false, "Boot")]
    [InlineData(ServiceStartType.System, false, false, "System")]
    [InlineData(ServiceStartType.Unknown, false, false, "Unknown")]
    public void ServiceInfo_FormattedStartType_MatchesExpected(
        ServiceStartType startType,
        bool isDelayed,
        bool hasTriggers,
        string expected)
    {
        ServiceInfo svc = CreateServiceInfo(startType: startType, isDelayed: isDelayed, hasTriggers: hasTriggers);
        Assert.Equal(expected, svc.FormattedStartType);
    }

    [Fact]
    public void ServiceHelper_GetServicesAndDetails_EnumeratesEventLog()
    {
        Dictionary<string, ServiceConfigSummary> configs = [with(StringComparer.OrdinalIgnoreCase)];
        List<ServiceInfo> services = ServiceHelper.GetServices(updatedConfigs: configs);

        Assert.NotEmpty(services);
        ServiceInfo? eventLog = services.FirstOrDefault(s =>
            s.ServiceName.Equals("EventLog", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(eventLog);
        Assert.False(string.IsNullOrWhiteSpace(eventLog.DisplayName));
        Assert.NotEqual(ServiceStartType.Unknown, eventLog.StartType);
        Assert.False(string.IsNullOrWhiteSpace(eventLog.IconPath));

        // Cached enumeration should produce identical startup config for EventLog
        List<ServiceInfo> cachedServices = ServiceHelper.GetServices(cachedConfigs: configs);
        ServiceInfo? cachedEventLog = cachedServices.FirstOrDefault(s =>
            s.ServiceName.Equals("EventLog", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(cachedEventLog);
        Assert.Equal(eventLog.StartType, cachedEventLog.StartType);
        Assert.Equal(eventLog.IsDelayedAutoStart, cachedEventLog.IsDelayedAutoStart);
        Assert.Equal(eventLog.HasTriggers, cachedEventLog.HasTriggers);

        ServiceDetails details = ServiceHelper.GetServiceDetails("EventLog");
        Assert.False(string.IsNullOrWhiteSpace(details.BinaryPathName));
        Assert.False(string.IsNullOrWhiteSpace(details.ExecutablePath));
    }

    [Fact]
    public void ServiceHelper_GetServices_PrunesStaleEntriesWhenUsingSameConfigDictionary()
    {
        Dictionary<string, ServiceConfigSummary> configs = [with(StringComparer.OrdinalIgnoreCase)];
        ServiceHelper.GetServices(updatedConfigs: configs);

        const string staleKey = "NonExistent_Ephemeral_UserSvc_12345";
        configs[staleKey] = new ServiceConfigSummary(ServiceStartType.Manual, false, false);

        ServiceHelper.GetServices(cachedConfigs: configs, updatedConfigs: configs);

        Assert.False(configs.ContainsKey(staleKey));
        Assert.True(configs.ContainsKey("EventLog"));
    }

    [Theory]
    [InlineData("C:\\Windows\\System32\\svchost.exe", true)]
    [InlineData("C:\\Windows\\SysWOW64\\svchost.exe", true)]
    [InlineData("svchost.exe", true)]
    [InlineData("C:\\Windows\\System32\\services.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSvchostExecutable_MatchesAnySvchostPath(string? path, bool expected)
    {
        Assert.Equal(expected, ServiceHelper.IsSvchostExecutable(path));
    }

    [Theory]
    [InlineData(ServiceState.StartPending, ServiceState.Running, true)]
    [InlineData(ServiceState.ContinuePending, ServiceState.Running, true)]
    [InlineData(ServiceState.StopPending, ServiceState.Running, false)]
    [InlineData(ServiceState.PausePending, ServiceState.Running, false)]
    [InlineData(ServiceState.StopPending, ServiceState.Stopped, true)]
    [InlineData(ServiceState.StartPending, ServiceState.Stopped, false)]
    [InlineData(ServiceState.PausePending, ServiceState.Paused, true)]
    [InlineData(ServiceState.StartPending, ServiceState.Paused, false)]
    public void IsPendingForTarget_MatchesOnlyDirectionalPendingStates(
        ServiceState current,
        ServiceState target,
        bool expected)
    {
        Assert.Equal(expected, current.IsPendingForTarget(target));
    }

    private static ServiceInfo CreateServiceInfo(
        ServiceState state = ServiceState.Running,
        ServiceStartType startType = ServiceStartType.Automatic,
        bool isDelayed = false,
        bool hasTriggers = false)
    {
        return new ServiceInfo(
            ServiceName: "TestSvc",
            DisplayName: "Test Service",
            State: state,
            ProcessId: 1234,
            Kind: ServiceKind.Win32OwnProcess,
            IsInteractive: false,
            CanStop: true,
            CanPauseAndContinue: false,
            StartType: startType,
            IsDelayedAutoStart: isDelayed,
            HasTriggers: hasTriggers);
    }
}

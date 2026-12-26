using Flow.Launcher.Core.Text;
using Flow.Launcher.Interop.Services;
using Flow.Launcher.Plugin.WindowsServices;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Plugins.WindowsServices;

public class WindowsServicesTests
{
    private static ServiceInfo MakeService(
        string name,
        string displayName,
        ServiceState state = ServiceState.Running,
        uint pid = 0,
        bool canStop = true,
        bool canPause = false,
        ServiceStartType startType = ServiceStartType.Automatic) => new(
            name,
            displayName,
            state,
            pid,
            ServiceKind.Win32OwnProcess,
            IsInteractive: false,
            CanStop: canStop,
            CanPauseAndContinue: canPause,
            StartType: startType,
            IsDelayedAutoStart: false,
            HasTriggers: false);

    [Fact]
    public void BuildElevatedPowerShellScript_EscapesQuotesAndTargetsExpectedCommands()
    {
        string restartScript = ServiceManager.BuildElevatedPowerShellScript("svc'test", ServiceAction.Restart);
        Assert.Contains("svc''test", restartScript);
        Assert.Contains("System.ServiceProcess", restartScript);
        Assert.Contains("WaitForStatus('Stopped'", restartScript);
        Assert.Contains("WaitForStatus('Running'", restartScript);

        string enableDelayedScript = ServiceManager.BuildElevatedPowerShellScript(
            "wuauserv", ServiceAction.EnableAndStartAutomaticDelayed);
        Assert.Contains("start= delayed-auto", enableDelayedScript);
        Assert.Contains("& $sc start 'wuauserv'", enableDelayedScript);

        string disableScript = ServiceManager.BuildElevatedPowerShellScript("wuauserv", ServiceAction.DisableAndStop);
        Assert.Contains("start= disabled", disableScript);
        Assert.Contains("& $sc stop 'wuauserv'", disableScript);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ServiceManager.BuildElevatedPowerShellScript("wuauserv", ServiceAction.Start));
    }

    [Fact]
    public async Task ExecuteQuery_AppliesExpectedRankingTiers()
    {
        Main plugin = new();
        await plugin.InitAsync(TestFactory.CreateInitContext());
        StringMatcher matcher = new();

        ServiceInfo svc1 = MakeService("wuauserv", "Windows Update", ServiceState.Running, pid: 4321);
        ServiceInfo svc2 = MakeService("WSearch", "Windows Search", ServiceState.Stopped, pid: 0, startType: ServiceStartType.Manual);
        ServicesSnapshot snapshot = new(
            [svc1, svc2],
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [svc1.ServiceName] = svc1.DisplayName,
                [svc2.ServiceName] = svc2.DisplayName
            });

        CancellationToken ct = TestContext.Current.CancellationToken;

        // Empty search with keyword lists all sorted alphabetically
        List<Result> all = [.. plugin.ExecuteQuery(TestFactory.CreateQuery("", "svc"), snapshot, matcher, ct)];
        Assert.Equal(["Windows Search", "Windows Update"], all.Select(r => r.Title));

        // PID exact match scores 2500
        Result pidMatch = Assert.Single(plugin.ExecuteQuery(TestFactory.CreateQuery("4321", "svc"), snapshot, matcher, ct));
        Assert.Equal("Windows Update", pidMatch.Title);
        Assert.Equal(2500, pidMatch.Score);

        // Exact ServiceName scores 2200
        Result exactName = Assert.Single(plugin.ExecuteQuery(TestFactory.CreateQuery("wuauserv", "svc"), snapshot, matcher, ct));
        Assert.Equal(2200, exactName.Score);

        // State metadata match ("Stopped") matches WSearch without +1000 name boost
        Result stateMatch = Assert.Single(plugin.ExecuteQuery(TestFactory.CreateQuery("Stopped", "svc"), snapshot, matcher, ct));
        Assert.Equal("Windows Search", stateMatch.Title);
        Assert.True(stateMatch.Score is > 0 and < 1000);
    }

    [Fact]
    public async Task LoadContextMenus_ReturnsStateAppropriateLifecycleActions()
    {
        Main plugin = new();
        await plugin.InitAsync(TestFactory.CreateInitContext());

        ServiceInfo running = MakeService("svc1", "Running Service", ServiceState.Running, canStop: true, canPause: true);
        List<ContextMenuItem> runningMenus =
        [
            .. plugin.LoadContextMenus(
                new Result { Title = running.DisplayName, ContextData = running },
                new ActionContext { ResultPosition = default })
        ];

        Assert.Contains(runningMenus, r => r.Header == "Restart");
        Assert.Contains(runningMenus, r => r.Header == "Stop");
        Assert.Contains(runningMenus, r => r.Header == "Pause");
        Assert.DoesNotContain(runningMenus, r => r.Header == "Start");
        Assert.Contains(runningMenus, r => r.IsSeparator);
        Assert.Contains(runningMenus, r => r.Header == "Disable");

        // Unexpected context data yields empty instead of throwing
        List<ContextMenuItem> empty =
        [
            .. plugin.LoadContextMenus(
                new Result { Title = "Bad", ContextData = "not-a-service" },
                new ActionContext { ResultPosition = default })
        ];
        Assert.Empty(empty);
    }
}

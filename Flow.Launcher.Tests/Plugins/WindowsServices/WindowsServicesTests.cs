using Flow.Launcher.Plugin.WindowsServices;

namespace Flow.Launcher.Tests.Plugins.WindowsServices;

public class WindowsServicesTests
{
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
}

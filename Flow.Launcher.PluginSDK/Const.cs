using System.IO;

namespace Flow.Launcher.PluginSDK;

public class Const
{
    /// <summary>
    /// The path to the icon of the Windows Settings app.
    /// </summary>  
    public static readonly string WindowsSettingsIcon = Path.Join(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        @"ImmersiveControlPanel\images\logo.targetsize-96_altform-unplated.png");
}

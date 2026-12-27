using System.Reflection;

namespace PowerLauncher.Core;

public static class Constant
{
    public const string PowerLauncher = "PowerLauncher";
    public const string Plugins = "Plugins";

    public static readonly string ProgramDirectory = AppContext.BaseDirectory;

    public static readonly string Version =
        typeof(Constant).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "<Unknown>";

    private static readonly string ImagesDirectory = Path.Combine(ProgramDirectory, "Images");
    public static readonly string DefaultIcon = Path.Combine(ImagesDirectory, "app.png");
    public static readonly string ErrorIcon = Path.Combine(ImagesDirectory, "app_error.png");

    public const string Settings = "Settings";
    public const string Cache = "Cache";
    public const string Logs = "Logs";
}

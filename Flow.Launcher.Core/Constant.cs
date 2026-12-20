using System.Reflection;

namespace Flow.Launcher.Core;

public static class Constant
{
    public const string FlowLauncher = "Flow.Launcher";
    public const string Plugins = "Plugins";

    public static readonly string ProgramDirectory = AppContext.BaseDirectory;

    public static readonly string Version =
        typeof(Constant).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "<Unknown>";

    private static readonly string ImagesDirectory = Path.Combine(ProgramDirectory, "Images");
    public static readonly string DefaultIcon = Path.Combine(ImagesDirectory, "app.png");
    public static readonly string ErrorIcon = Path.Combine(ImagesDirectory, "app_error.png");
    public static readonly string MissingImgIcon = Path.Combine(ImagesDirectory, "app_missing_img.png");
    public static readonly string LoadingImgIcon = Path.Combine(ImagesDirectory, "loading.png");
    public static readonly string ImageIcon = Path.Combine(ImagesDirectory, "image.png");

    public const string Settings = "Settings";
    public const string Cache = "Cache";
}

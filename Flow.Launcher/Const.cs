using System.Windows;

namespace Flow.Launcher;

internal static class Const
{
    public const double ItemHeightSize = 58;
    public const double MinWindowWidth = 400;
    public const double WindowWidthStep = 100;
    public const int MinResultsToShow = 2;
    public const int MaxResultsToShow = 17;
    public const int PluginPriorityMultiplier = 150;
    public static readonly Thickness ResultListMargin = new(0, 10, 0, 10);
    public static readonly Thickness PreviewMargin = new(0, 0, 10, 5);
}

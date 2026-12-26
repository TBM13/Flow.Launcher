using System.Windows;
using System.Windows.Media;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Resources;

public class IconTests
{
    public static TheoryData<string, string, double, double> ExpectedIcons => new()
    {
        { "/Flow.Launcher.PluginSDK;component/Resources/Icons.xaml", "ThemesIcon", 50, 50 },
        { "/Flow.Launcher.PluginSDK;component/Resources/Icons.xaml", "PluginsIcon", 50, 50 },
        { "/Flow.Launcher.PluginSDK;component/Resources/Icons.xaml", "HotkeysIcon", 54, 54 },
        { "/Flow.Launcher.PluginSDK;component/Resources/Icons.xaml", "InfoIcon", 64, 64 },
        { "/Flow.Launcher.PluginSDK;component/Resources/Icons.xaml", "LoadingIcon", 64, 64 },
        { "/Flow.Launcher.PluginSDK;component/Resources/Icons.xaml", "ImageIcon", 96, 96 },
        { "/Flow.Launcher.PluginSDK;component/Resources/Icons.xaml", "AppIcon", 96, 96 },
        { "/Flow.Launcher.PluginSDK;component/Resources/Icons.xaml", "AppErrorIcon", 96, 96 },
        { "/Flow.Launcher.Plugin.WindowsTasks;component/Resources/Icons.xaml", "WindowsTasksIcon", 96, 96 },
        { "/Flow.Launcher.Plugin.WindowsTasks;component/Resources/Icons.xaml", "WindowsTasksDisabledIcon", 96, 96 },
        { "/Flow.Launcher.Plugin.WindowsRegistry;component/Resources/Icons.xaml", "BinaryIcon", 20, 20 },
        { "/Flow.Launcher.Plugin.WindowsRegistry;component/Resources/Icons.xaml", "DWordIcon", 20, 20 },
        { "/Flow.Launcher.Plugin.WindowsRegistry;component/Resources/Icons.xaml", "QWordIcon", 20, 20 },
        { "/Flow.Launcher.Plugin.WindowsRegistry;component/Resources/Icons.xaml", "StringIcon", 20, 20 },
        { "/Flow.Launcher.Plugin.ProcessKiller;component/Resources/Icons.xaml", "ProcessKillerIcon", 96, 96 },
        { "/Flow.Launcher.Plugin.ColorPicker;component/Resources/Icons.xaml", "ColorPickerIcon", 128, 128 },
        { "/Flow.Launcher.Plugin.ClipboardHistory;component/Resources/Icons.xaml", "ClipboardHistoryIcon", 96, 96 },
        { "/Flow.Launcher.Plugin.Program;component/Resources/Icons.xaml", "ProgramsSearchIcon", 96, 96 },
        { "/Flow.Launcher.Plugin.Calculator;component/Resources/Icons.xaml", "CalculatorIcon", 96, 96 },
    };

    [Theory]
    [MemberData(nameof(ExpectedIcons))]
    public void Icon_IsFrozenAndPreservesViewBox(string resourceUri, string resourceKey, double expectedWidth, double expectedHeight)
    {
        StaThreadHelper.Run(() =>
        {
            ResourceDictionary dict = (ResourceDictionary)Application.LoadComponent(
                new Uri(resourceUri, UriKind.Relative));

            DrawingImage image = Assert.IsType<DrawingImage>(dict[resourceKey]);
            Assert.True(image.IsFrozen, $"{resourceKey} should be frozen.");
            Assert.Equal(expectedWidth, image.Width, precision: 2);
            Assert.Equal(expectedHeight, image.Height, precision: 2);

            AssertDrawingIsFrozen(image.Drawing, resourceKey);
        });
    }

    private static void AssertDrawingIsFrozen(Drawing drawing, string path)
    {
        Assert.True(drawing.IsFrozen, $"{path} drawing should be frozen.");

        switch (drawing)
        {
            case DrawingGroup group:
                if (group.ClipGeometry is not null)
                    Assert.True(group.ClipGeometry.IsFrozen, $"{path} ClipGeometry should be frozen.");
                if (group.Transform is not null)
                    Assert.True(group.Transform.IsFrozen, $"{path} Transform should be frozen.");
                for (int i = 0; i < group.Children.Count; i++)
                    AssertDrawingIsFrozen(group.Children[i], $"{path}.Children[{i}]");
                break;

            case GeometryDrawing geometryDrawing:
                if (geometryDrawing.Geometry is not null)
                    Assert.True(geometryDrawing.Geometry.IsFrozen, $"{path} Geometry should be frozen.");
                if (geometryDrawing.Brush is not null)
                    Assert.True(geometryDrawing.Brush.IsFrozen, $"{path} Brush should be frozen.");
                if (geometryDrawing.Pen is not null)
                    Assert.True(geometryDrawing.Pen.IsFrozen, $"{path} Pen should be frozen.");
                break;
        }
    }
}

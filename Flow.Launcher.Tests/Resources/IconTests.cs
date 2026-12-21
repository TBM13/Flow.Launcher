using System.Windows;
using System.Windows.Media;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Resources;

public class IconTests
{
    public static TheoryData<string, double, double> ExpectedIcons => new()
    {
        { "ThemesIcon", 50, 50 },
        { "PluginsIcon", 50, 50 },
        { "HotkeysIcon", 54, 54 },
        { "InfoIcon", 64, 64 },
        { "LoadingIcon", 64, 64 },
        { "ImageIcon", 96, 96 },
        { "MissingImgIcon", 96, 96 },
        { "ErrorIcon", 96, 96 },
    };

    [Theory]
    [MemberData(nameof(ExpectedIcons))]
    public void Icon_IsFrozenAndPreservesViewBox(string resourceKey, double expectedWidth, double expectedHeight)
    {
        StaThreadHelper.Run(() =>
        {
            ResourceDictionary dict = (ResourceDictionary)Application.LoadComponent(
                new Uri("/Flow.Launcher;component/Resources/Icons.xaml", UriKind.Relative));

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

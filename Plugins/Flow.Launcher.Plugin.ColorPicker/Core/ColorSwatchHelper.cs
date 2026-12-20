using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;

namespace Flow.Launcher.Plugin.ColorPicker.Core;

/// <summary>
/// Renders lightweight frozen vector color swatch <see cref="ImageSource"/>s for Flow Launcher results.
/// </summary>
public static class ColorSwatchHelper
{
    private const int MaxCacheEntries = 128;
    private static readonly ConcurrentDictionary<(ColorModel Color, int Size, int Radius), ImageSource> Cache = new();

    public static ImageSource CreateSwatchIcon(ColorModel color, double size = 32, double cornerRadius = 6)
    {
        var key = (color, (int)Math.Round(size), (int)Math.Round(cornerRadius));
        if (Cache.TryGetValue(key, out ImageSource? cached))
            return cached;

        if (Cache.Count >= MaxCacheEntries)
            Cache.Clear();

        ImageSource created = BuildSwatchIcon(color, size, cornerRadius);
        return Cache.GetOrAdd(key, created);
    }

    private static ImageSource BuildSwatchIcon(ColorModel color, double size, double cornerRadius)
    {
        DrawingGroup group = new();

        Rect rect = new(1, 1, size - 2, size - 2);
        RectangleGeometry clipGeometry = new(rect, cornerRadius, cornerRadius);
        clipGeometry.Freeze();

        if (color.HasAlpha)
        {
            DrawingGroup checkerGroup = new() { ClipGeometry = clipGeometry };
            SolidColorBrush lightTile = new(Color.FromRgb(230, 230, 230));
            SolidColorBrush darkTile = new(Color.FromRgb(180, 180, 180));
            lightTile.Freeze();
            darkTile.Freeze();

            double tile = 6;
            for (double y = rect.Top; y < rect.Bottom; y += tile)
            {
                for (double x = rect.Left; x < rect.Right; x += tile)
                {
                    bool isDark = (((int)((x - rect.Left) / tile)) + ((int)((y - rect.Top) / tile))) % 2 == 1;
                    checkerGroup.Children.Add(new GeometryDrawing(
                        isDark ? darkTile : lightTile,
                        null,
                        new RectangleGeometry(new Rect(x, y, tile, tile))));
                }
            }

            group.Children.Add(checkerGroup);
        }

        SolidColorBrush fill = new(color.ToMediaColor());
        fill.Freeze();

        // Neutral translucent border ensures both white and black swatches remain distinct on light and dark themes
        SolidColorBrush borderBrush = new(color.IsLight
            ? Color.FromArgb(90, 0, 0, 0)
            : Color.FromArgb(80, 255, 255, 255));
        borderBrush.Freeze();

        Pen pen = new(borderBrush, 1.2);
        pen.Freeze();

        group.Children.Add(new GeometryDrawing(fill, pen, clipGeometry));
        group.Freeze();

        DrawingImage image = new(group);
        image.Freeze();
        return image;
    }
}

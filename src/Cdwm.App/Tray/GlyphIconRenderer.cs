using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cdwm.Core.Icons;
using Cdwm.Platform.Windows.Windowing;

namespace Cdwm.App.Tray;

public static class GlyphIconRenderer
{
    // Absolute flattening tolerance in glyph units: the default (0.25) is coarse for a 16-unit icon box.
    private const double CombineTolerance = 0.001;

    public static Glyph FallbackSquare { get; } = new(16, 16, [new GlyphRect(2, 2, 12, 12, 0, 0)]);

    // In the glyph's own box; each shape keeps its own fill rule.
    public static Geometry ToGeometry(Glyph glyph)
    {
        ArgumentNullException.ThrowIfNull(glyph);

        Geometry result = Geometry.Empty;
        foreach (var shape in glyph.Shapes)
        {
            var geometry = ShapeGeometry(shape);
            result = result.IsEmpty()
                ? geometry
                : Geometry.Combine(result, geometry, GeometryCombineMode.Union, null, CombineTolerance, ToleranceType.Absolute);
        }

        if (result.CanFreeze)
            result.Freeze();
        return result;
    }

    // Scaled uniformly to fit the size×size box and centred.
    public static Geometry Fit(Geometry glyphGeometry, Glyph glyph, double size)
    {
        var scale = glyph.Width > 0 && glyph.Height > 0 ? Math.Min(size / glyph.Width, size / glyph.Height) : 1;
        var placed = glyphGeometry.Clone();
        placed.Transform = new TransformGroup
        {
            Children =
            {
                new ScaleTransform(scale, scale),
                new TranslateTransform((size - glyph.Width * scale) / 2, (size - glyph.Height * scale) / 2),
            },
        };
        placed.Freeze();
        return placed;
    }

    // Caller owns the returned HICON (TrayIconGeometry.DestroyIcon); 0 when the shell refused to create it.
    public static nint RenderIcon(Glyph glyph, int sizePx, Color color)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sizePx, 0);

        var brush = new SolidColorBrush(color);
        brush.Freeze();

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawGeometry(brush, null, Fit(ToGeometry(glyph), glyph, sizePx));

        var bitmap = new RenderTargetBitmap(sizePx, sizePx, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var pixels = new uint[sizePx * sizePx];
        bitmap.CopyPixels(pixels, sizePx * sizeof(uint), 0);
        return TrayIconGeometry.CreateIcon(sizePx, pixels);
    }

    private static Geometry ShapeGeometry(GlyphShape shape) => shape switch
    {
        GlyphRect r => new RectangleGeometry(new Rect(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height)), r.Rx, r.Ry),
        GlyphPath p => PathGeometry(p),
        _ => throw new NotSupportedException($"glyph shape {shape.GetType().Name} is not drawable"),
    };

    private static Geometry PathGeometry(GlyphPath path)
    {
        var geometry = Geometry.Parse(path.Data).Clone();
        if (geometry is StreamGeometry stream)
            stream.FillRule = path.EvenOdd ? FillRule.EvenOdd : FillRule.Nonzero;
        else if (geometry is PathGeometry pathGeometry)
            pathGeometry.FillRule = path.EvenOdd ? FillRule.EvenOdd : FillRule.Nonzero;

        geometry.Transform = new TransformGroup
        {
            Children =
            {
                new ScaleTransform(path.Scale, path.Scale),
                new TranslateTransform(path.OffsetX, path.OffsetY),
            },
        };
        return geometry;
    }
}

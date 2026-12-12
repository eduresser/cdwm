namespace Cdwm.Core.Overlays;

// What a ring bitmap depends on; a ring that only moved keeps the same key and needs no new bitmap.
public readonly record struct RingBitmapKey(int Width, int Height, int Stroke, int Radius, bool SquareTop, uint Argb)
{
    public static RingBitmapKey From(in Ring ring) =>
        new(ring.Outer.Width, ring.Outer.Height, ring.Stroke, ring.OuterRadius, ring.SquareTop, ring.Argb);
}

// Output pixels are 0xAARRGGBB premultiplied, i.e. BGRA in memory, as UpdateLayeredWindow expects.
public static class RingRasterizer
{
    private const double PreviewFillAlpha = 0.2;

    public static void Rasterize(int w, int h, int stroke, int radius, bool squareTop, uint argb, Span<uint> premultiplied)
    {
        Validate(w, h, premultiplied);
        if (stroke < 1)
            throw new ArgumentOutOfRangeException(nameof(stroke), stroke, "Stroke must be at least 1 px.");

        var shape = new Shape(w, h, stroke, radius, squareTop);
        Fill(shape, argb, 0.0, premultiplied);
    }

    public static void RasterizePreview(int w, int h, int radius, uint argb, Span<uint> premultiplied, int border = 2)
    {
        Validate(w, h, premultiplied);
        if (border < 1)
            throw new ArgumentOutOfRangeException(nameof(border), border, "Border must be at least 1 px.");

        var shape = new Shape(w, h, border, radius, squareTop: false);
        Fill(shape, argb, PreviewFillAlpha, premultiplied);
    }

    private static void Validate(int w, int h, Span<uint> buffer)
    {
        if (w <= 0)
            throw new ArgumentOutOfRangeException(nameof(w), w, "Width must be positive.");
        if (h <= 0)
            throw new ArgumentOutOfRangeException(nameof(h), h, "Height must be positive.");
        if (buffer.Length < (long)w * h)
            throw new ArgumentException($"Buffer holds {buffer.Length} pixels; {w}x{h} needs {(long)w * h}.", nameof(buffer));
    }

    private static void Fill(in Shape shape, uint argb, double interiorAlpha, Span<uint> buffer)
    {
        var interior = Encode(argb, interiorAlpha);
        // Rows clear of every corner only need the left and right bands computed; the middle is uniform interior.
        var bandStart = Math.Max(shape.RadiusTop, shape.Stroke) + 1;
        var bandEnd = shape.Height - Math.Max(shape.RadiusBottom, shape.Stroke) - 1;
        var edge = shape.Stroke + 2;

        for (var y = 0; y < shape.Height; y++)
        {
            var row = buffer.Slice(y * shape.Width, shape.Width);
            var yc = y + 0.5;
            if (yc >= bandStart && yc <= bandEnd && 2 * edge < shape.Width)
            {
                for (var x = 0; x < edge; x++)
                    row[x] = Pixel(shape, x + 0.5, yc, argb, interiorAlpha);
                row[edge..(shape.Width - edge)].Fill(interior);
                for (var x = shape.Width - edge; x < shape.Width; x++)
                    row[x] = Pixel(shape, x + 0.5, yc, argb, interiorAlpha);
            }
            else
            {
                for (var x = 0; x < shape.Width; x++)
                    row[x] = Pixel(shape, x + 0.5, yc, argb, interiorAlpha);
            }
        }
    }

    private static uint Pixel(in Shape s, double xc, double yc, uint argb, double interiorAlpha)
    {
        var inShape = Coverage(-s.OuterDistance(xc, yc));
        if (inShape == 0)
            return 0;
        var inInterior = s.HasInterior ? Coverage(-s.InnerDistance(xc, yc)) : 0.0;
        var stroke = inShape * (1 - inInterior);
        return Encode(argb, stroke + interiorAlpha * inShape * inInterior);
    }

    // A 1 px anti-aliased edge: full coverage half a pixel inside, none half a pixel outside.
    private static double Coverage(double insideDistance) => Math.Clamp(0.5 + insideDistance, 0.0, 1.0);

    private static uint Encode(uint argb, double coverage)
    {
        var a = (uint)Math.Round((argb >> 24) * coverage, MidpointRounding.AwayFromZero);
        if (a == 0)
            return 0;
        var r = Premultiply((argb >> 16) & 0xFF, a);
        var g = Premultiply((argb >> 8) & 0xFF, a);
        var b = Premultiply(argb & 0xFF, a);
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    private static uint Premultiply(uint channel, uint alpha) =>
        (uint)Math.Round(channel * alpha / 255.0, MidpointRounding.AwayFromZero);

    private readonly struct Shape
    {
        public readonly int Width;
        public readonly int Height;
        public readonly int Stroke;
        public readonly int RadiusTop;
        public readonly int RadiusBottom;
        private readonly double _cx;
        private readonly double _cy;
        private readonly double _innerHalfW;
        private readonly double _innerHalfH;

        public Shape(int w, int h, int stroke, int radius, bool squareTop)
        {
            Width = w;
            Height = h;
            Stroke = stroke;
            var r = Math.Clamp(radius, 0, Math.Min(w, h) / 2);
            RadiusBottom = r;
            RadiusTop = squareTop ? 0 : r;
            _cx = w / 2.0;
            _cy = h / 2.0;
            _innerHalfW = _cx - stroke;
            _innerHalfH = _cy - stroke;
        }

        public bool HasInterior => _innerHalfW > 0 && _innerHalfH > 0;

        public double OuterDistance(double xc, double yc) =>
            Distance(xc - _cx, yc - _cy, _cx, _cy, RadiusTop, RadiusBottom);

        public double InnerDistance(double xc, double yc) =>
            Distance(xc - _cx, yc - _cy, _innerHalfW, _innerHalfH,
                Math.Max(0, RadiusTop - Stroke), Math.Max(0, RadiusBottom - Stroke));

        // Signed distance to a centred rounded rectangle: negative inside, positive outside.
        private static double Distance(double px, double py, double halfW, double halfH, int radiusTop, int radiusBottom)
        {
            var r = Math.Min(py < 0 ? radiusTop : radiusBottom, Math.Min(halfW, halfH));
            var qx = Math.Abs(px) - halfW + r;
            var qy = Math.Abs(py) - halfH + r;
            var outside = Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2));
            return outside + Math.Min(Math.Max(qx, qy), 0) - r;
        }
    }
}

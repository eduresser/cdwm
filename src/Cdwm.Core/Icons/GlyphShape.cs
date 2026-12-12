namespace Cdwm.Core.Icons;

public abstract record GlyphShape;

public sealed record GlyphRect(double X, double Y, double Width, double Height, double Rx, double Ry) : GlyphShape;

// Path coordinates are mapped as (p × Scale) + Offset; Data stays verbatim from the file.
public sealed record GlyphPath(string Data, double OffsetX, double OffsetY, bool EvenOdd, double Scale = 1) : GlyphShape;

public sealed record Glyph(double Width, double Height, IReadOnlyList<GlyphShape> Shapes);

using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Sizing;

public readonly record struct SizeConstraints(Size DeclaredMin, Size DeclaredMax, Size LearnedMin)
{
    // Below this a slot is unusable even when the application says it would accept less.
    public static readonly Size Floor = new(200, 120);

    // Absurd declarations must not take the whole screen.
    public static readonly Size DeclaredCap = new(1400, 900);

    public static readonly SizeConstraints None = default;

    public Size CappedDeclaredMin => CapDeclared(DeclaredMin);

    public Size KnownMin => Max(CappedDeclaredMin, Positive(LearnedMin));

    public Size EffectiveMin => Max(Floor, KnownMin);

    public bool IsFixedSize =>
        !DeclaredMin.IsEmpty && DeclaredMin == DeclaredMax;

    public int EffectiveMinAlong(Axis axis) => EffectiveMin.Along(axis);

    public static Size CapDeclared(Size declared) => new(
        Math.Clamp(declared.Width, 0, DeclaredCap.Width),
        Math.Clamp(declared.Height, 0, DeclaredCap.Height));

    private static Size Positive(Size size) => new(Math.Max(0, size.Width), Math.Max(0, size.Height));

    private static Size Max(Size a, Size b) => new(Math.Max(a.Width, b.Width), Math.Max(a.Height, b.Height));
}

public interface IConstraintSource
{
    SizeConstraints Of(WindowId w);
}

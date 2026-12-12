using Cdwm.Core.Geometry;

namespace Cdwm.Core.Overlays;

// Argb is straight (not premultiplied) 0xAARRGGBB. Anchor is the window the ring sits directly below.
public readonly record struct Ring(Rect Outer, int Stroke, int OuterRadius, bool SquareTop, uint Argb, WindowId Anchor);

// Two optional slots instead of a list so plans compare by value and unchanged plans can be skipped.
public readonly record struct OutlinePlan(Ring? First, Ring? Second)
{
    public static OutlinePlan Hidden => default;

    public bool IsHidden => First is null && Second is null;

    public int Count => (First is null ? 0 : 1) + (Second is null ? 0 : 1);

    public IReadOnlyList<Ring> Rings => (First, Second) switch
    {
        ({ } a, { } b) => [a, b],
        ({ } a, null) => [a],
        (null, { } b) => [b],
        _ => [],
    };
}

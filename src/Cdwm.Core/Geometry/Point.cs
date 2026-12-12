namespace Cdwm.Core.Geometry;

public readonly record struct Point(int X, int Y)
{
    public Point Offset(int dx, int dy) => new(X + dx, Y + dy);
}

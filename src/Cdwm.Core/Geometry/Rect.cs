namespace Cdwm.Core.Geometry;

// Right and Bottom are exclusive, matching Win32 RECT.
public readonly record struct Rect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public Point Location => new(X, Y);

    public Size Size => new(Width, Height);

    public Point Center => new(X + Width / 2, Y + Height / 2);

    public static Rect FromEdges(int left, int top, int right, int bottom) =>
        new(left, top, right - left, bottom - top);

    public Rect Inset(int amount) => Inset(amount, amount, amount, amount);

    public Rect Inset(int left, int top, int right, int bottom) =>
        new(X + left, Y + top, Math.Max(0, Width - left - right), Math.Max(0, Height - top - bottom));

    public Rect Offset(int dx, int dy) => this with { X = X + dx, Y = Y + dy };

    public bool Contains(Point point) =>
        point.X >= X && point.X < Right && point.Y >= Y && point.Y < Bottom;

    public bool Contains(Rect other) =>
        other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;

    public bool Intersects(Rect other) =>
        !IsEmpty && !other.IsEmpty &&
        other.X < Right && X < other.Right && other.Y < Bottom && Y < other.Bottom;

    public Rect? Intersection(Rect other)
    {
        var left = Math.Max(X, other.X);
        var top = Math.Max(Y, other.Y);
        var right = Math.Min(Right, other.Right);
        var bottom = Math.Min(Bottom, other.Bottom);
        return right > left && bottom > top ? FromEdges(left, top, right, bottom) : null;
    }

    public int EdgeCoordinate(Edge edge) => edge switch
    {
        Edge.Left => X,
        Edge.Top => Y,
        Edge.Right => Right,
        Edge.Bottom => Bottom,
        _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null),
    };

    public Point EdgeMidpoint(Edge edge) => edge switch
    {
        Edge.Left => new(X, Y + Height / 2),
        Edge.Top => new(X + Width / 2, Y),
        Edge.Right => new(Right, Y + Height / 2),
        Edge.Bottom => new(X + Width / 2, Bottom),
        _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null),
    };

    public int Extent(Axis axis) => axis == Axis.Row ? Width : Height;

    public int Start(Axis axis) => axis == Axis.Row ? X : Y;
}

namespace Cdwm.Core.Geometry;

public enum Direction
{
    Left,
    Right,
    Up,
    Down,
}

public static class DirectionExtensions
{
    public static Axis ToAxis(this Direction direction) =>
        direction is Direction.Left or Direction.Right ? Axis.Row : Axis.Column;

    public static bool IsBefore(this Direction direction) =>
        direction is Direction.Left or Direction.Up;

    public static Direction Opposite(this Direction direction) => direction switch
    {
        Direction.Left => Direction.Right,
        Direction.Right => Direction.Left,
        Direction.Up => Direction.Down,
        Direction.Down => Direction.Up,
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, null),
    };

    public static Edge ToEdge(this Direction direction) => direction switch
    {
        Direction.Left => Edge.Left,
        Direction.Right => Edge.Right,
        Direction.Up => Edge.Top,
        Direction.Down => Edge.Bottom,
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, null),
    };
}

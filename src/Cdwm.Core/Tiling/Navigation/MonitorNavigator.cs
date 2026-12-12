using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Navigation;

public static class MonitorNavigator
{
    public static string? Next(Rect current, Direction dir, IReadOnlyList<(string id, Rect bounds)> monitors)
    {
        string? best = null;
        var bestDistance = long.MaxValue;
        foreach (var (id, bounds) in monitors)
        {
            if (!LiesFullyOnSide(current, bounds, dir))
            {
                continue;
            }

            var distance = GeometricFocus.SquaredDistance(bounds.Center, current.Center);
            if (distance < bestDistance)
            {
                best = id;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static bool LiesFullyOnSide(Rect current, Rect other, Direction dir) => dir switch
    {
        Direction.Left => other.Right <= current.X,
        Direction.Right => other.X >= current.Right,
        Direction.Up => other.Bottom <= current.Y,
        Direction.Down => other.Y >= current.Bottom,
        _ => false,
    };
}

using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Navigation;

public sealed record FocusWindow(
    WindowId Id,
    Rect Visible,
    bool Tiled,
    bool OnCurrentDesktop = true,
    bool Minimized = false,
    bool Maximized = false,
    bool Fullscreen = false,
    bool Cloaked = false,
    bool ActiveInStack = true);

public static class GeometricFocus
{
    // Input order is focus recency (most recent first); it breaks distance ties.
    public static IReadOnlyList<(WindowId id, Rect visible)> Candidates(IEnumerable<FocusWindow> windows)
    {
        var result = new List<(WindowId id, Rect visible)>();
        foreach (var w in windows)
        {
            if (!w.Tiled || !w.OnCurrentDesktop || w.Minimized || w.Maximized || w.Fullscreen || w.Cloaked ||
                !w.ActiveInStack || w.Visible.IsEmpty)
            {
                continue;
            }

            result.Add((w.Id, w.Visible));
        }

        return result;
    }

    public static WindowId? Next(WindowId focused, Direction dir, IReadOnlyList<(WindowId id, Rect visible)> candidates)
    {
        foreach (var (id, visible) in candidates)
        {
            if (id == focused)
            {
                return Next(visible, dir, candidates, focused);
            }
        }

        return null;
    }

    public static WindowId? Next(
        Rect origin,
        Direction dir,
        IReadOnlyList<(WindowId id, Rect visible)> candidates,
        WindowId? exclude = null)
    {
        WindowId? best = null;
        var bestDistance = long.MaxValue;
        foreach (var (id, visible) in candidates)
        {
            if (id == exclude || !LiesOnSide(origin, visible, dir))
            {
                continue;
            }

            var distance = SquaredDistance(visible.EdgeMidpoint(dir.Opposite().ToEdge()), origin.EdgeMidpoint(dir.ToEdge()));
            if (distance < bestDistance)
            {
                best = id;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static bool LiesOnSide(Rect a, Rect b, Direction dir) => dir switch
    {
        Direction.Left => b.X < a.X,
        Direction.Right => b.X > a.X,
        Direction.Up => b.Y < a.Y,
        Direction.Down => b.Y > a.Y,
        _ => false,
    };

    internal static long SquaredDistance(Point a, Point b)
    {
        long dx = a.X - b.X;
        long dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }
}

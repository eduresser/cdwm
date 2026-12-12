using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Sizing;

public static class FitInside
{
    private const int Tolerance = 1;

    // `top` keeps a stack's members under its tab bar.
    public static Rect Bounds(Rect workArea, Gaps gaps, int top)
    {
        var edge = gaps.Outer + gaps.Inner;
        return Rect.FromEdges(
            workArea.X + edge,
            workArea.Y + edge + top,
            Math.Max(workArea.X + edge, workArea.Right - edge),
            Math.Max(workArea.Y + edge + top, workArea.Bottom - edge));
    }

    // Growing a refused slot from its origin would push it past the screen edge; asking for the minimum shifted
    // inside overlaps the neighbours instead.
    public static Rect Request(Rect slot, Size min, Rect bounds)
    {
        var result = slot;
        if (min.Width > slot.Width)
        {
            var width = Math.Min(min.Width, bounds.Width);
            result = result with { X = ShiftInside(slot.X, width, bounds.X, bounds.Right), Width = width };
        }

        if (min.Height > slot.Height)
        {
            var height = Math.Min(min.Height, bounds.Height);
            result = result with { Y = ShiftInside(slot.Y, height, bounds.Y, bounds.Bottom), Height = height };
        }

        return result;
    }

    public static Rect? PullInside(Rect observed, Rect bounds)
    {
        var x = ShiftInside(observed.X, Math.Min(observed.Width, bounds.Width), bounds.X, bounds.Right);
        var y = ShiftInside(observed.Y, Math.Min(observed.Height, bounds.Height), bounds.Y, bounds.Bottom);
        if (Math.Abs(x - observed.X) <= Tolerance && Math.Abs(y - observed.Y) <= Tolerance)
        {
            return null;
        }

        return observed with { X = x, Y = y };
    }

    private static int ShiftInside(int position, int length, int lo, int hi) =>
        Math.Max(lo, Math.Min(position, hi - length));
}

using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Sizing;

public static class FloatingSize
{
    public static readonly Size Fallback = new(320, 240);

    // A zero declared min or max means unset.
    public static Size First(Size wanted, SizeConstraints c, Rect workArea) => new(
        Along(wanted.Width, c.DeclaredMin.Width, c.DeclaredMax.Width, Fallback.Width, workArea.Width),
        Along(wanted.Height, c.DeclaredMin.Height, c.DeclaredMax.Height, Fallback.Height, workArea.Height));

    private static int Along(int wanted, int declaredMin, int declaredMax, int fallback, int area)
    {
        var twoThirds = area / 3 * 2;
        var min = declaredMin > 0 ? declaredMin : fallback;
        var max = declaredMax > 0 ? declaredMax : Math.Max(min, twoThirds);

        var length = wanted;
        if (length > max)
        {
            length = twoThirds;
            if (declaredMax > 0)
            {
                length = Math.Min(declaredMax, length);
            }

            length = Math.Max(min, length);
        }

        return Math.Min(Math.Max(length, min), area);
    }
}

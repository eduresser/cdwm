using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

public readonly record struct Gaps(int Inner, int Outer)
{
    public Rect Usable(Rect workArea) => workArea.Inset(Outer);

    // A side facing another node gets half the inner gap (the trailing side takes the odd pixel, so two
    // neighbours are always exactly Inner apart); a side facing the area edge gets the whole inner gap.
    public Rect InsetLeaf(Rect slot, Neighbours neighbours)
    {
        var leading = Inner / 2;
        var trailing = Inner - leading;
        return slot.Inset(
            neighbours.Left ? leading : Inner,
            neighbours.Top ? leading : Inner,
            neighbours.Right ? trailing : Inner,
            neighbours.Bottom ? trailing : Inner);
    }
}

public readonly record struct Neighbours(bool Left, bool Top, bool Right, bool Bottom)
{
    public Neighbours Within(Axis axis, int index, int count) => axis == Axis.Row
        ? this with { Left = Left || index > 0, Right = Right || index < count - 1 }
        : this with { Top = Top || index > 0, Bottom = Bottom || index < count - 1 };
}

using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

public static class TreeLayout
{
    // Rescales every group's sizes to its new length, records LastRect on every node and returns the
    // gapped rect of each leaf in pre-order.
    public static IReadOnlyList<(Leaf Leaf, Rect Rect)> Compute(Node? root, Rect workArea, Gaps gaps)
    {
        var placed = new List<(Leaf, Rect)>();
        if (root is not null)
            Place(root, gaps.Usable(workArea), default, gaps, placed);
        return placed;
    }

    private static void Place(Node node, Rect slot, Neighbours neighbours, Gaps gaps, List<(Leaf, Rect)> placed)
    {
        switch (node)
        {
            case Leaf leaf:
                var rect = gaps.InsetLeaf(slot, neighbours);
                leaf.LastRect = rect;
                placed.Add((leaf, rect));
                break;

            case Group group:
                group.LastRect = slot;
                var count = group.Children.Count;
                if (count == 0)
                    return;

                var length = slot.Extent(group.Axis);
                // A mismatched size vector is the self-audit's to repair; until then lay out evenly.
                List<int> sizes;
                if (group.Sizes.Count == count)
                {
                    SizeVector.Rescale(group.Sizes, length);
                    sizes = group.Sizes;
                }
                else
                {
                    sizes = SizeVector.Even(length, count);
                }

                var offset = slot.Start(group.Axis);
                for (var i = 0; i < count; i++)
                {
                    var child = group.Axis == Axis.Row
                        ? slot with { X = offset, Width = sizes[i] }
                        : slot with { Y = offset, Height = sizes[i] };
                    offset += sizes[i];
                    Place(group.Children[i], child, neighbours.Within(group.Axis, i, count), gaps, placed);
                }

                break;
        }
    }
}

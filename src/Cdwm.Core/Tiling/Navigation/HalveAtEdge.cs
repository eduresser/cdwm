using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tiling.Navigation;

// Before leaving the workspace the node takes half the work area at that edge, the rest of the layout the
// other half: the layout it would get coming back from the neighbouring workspace.
public static class HalveAtEdge
{
    // False when the node is already there, would not grow or the result cannot fit; the tree is then untouched.
    public static bool TryApply(TilingTree tree, Node node, Direction dir, MoveContext context)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(node);

        var trial = MovePlanner.CloneWith(tree, node, out var copy);
        if (copy is null || !Apply(trial, copy, dir, context))
            return false;

        // Deterministic: the same edit on the live tree succeeds as it did on the copy.
        return Apply(tree, node, dir, context);
    }

    private static bool Apply(TilingTree tree, Node node, Direction dir, MoveContext context)
    {
        var along = dir.ToAxis();
        var edge = dir.IsBefore() ? 0 : 1;
        if (ReferenceEquals(tree.Root, node) || tree.ParentOf(node) is not { } parent)
            return false;
        if (tree.Root is Group { Children.Count: 2 } top && top.Axis == along && ReferenceEquals(top.Children[edge], node))
            return false;

        var was = node.LastRect.Extent(along);
        var usable = context.Gaps.Usable(context.Area);
        var total = usable.Extent(along);

        var index = parent.Children.IndexOf(node);
        var count = parent.Children.Count;
        parent.Children.RemoveAt(index);
        parent.FocusPath.RemoveAll(entry => ReferenceEquals(entry, node));
        if (parent.Sizes.Count == count)
            SizeVector.RemoveAt(parent.Sizes, index);
        if (parent.Children.Count == 1)
            tree.Replace(parent, parent.Children[0]);

        var rest = tree.Root!;
        var half = new Group(along, edge == 0 ? [node, rest] : [rest, node], Split(total, total / 2, edge))
        {
            LastRect = usable,
        };
        tree.Root = half;

        // Fitting is structural, so the half stands as is; the layout clamp shrinks it for the minimums.
        return half.Sizes[edge] > was + context.Gaps.Inner && Fits(tree, context);
    }

    private static List<int> Split(int total, int mine, int edge) =>
        edge == 0 ? [mine, total - mine] : [total - mine, mine];

    private static bool Fits(TilingTree tree, MoveContext context) =>
        Clamp.Fits(tree, context.Area, context.Gaps, context.Minimums, context.TabBarHeight);
}

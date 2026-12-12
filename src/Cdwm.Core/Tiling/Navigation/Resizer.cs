using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tiling.Navigation;

// The two children of Group on each side of the seam: Index holds the climbed-from node, Neighbour the other.
public readonly record struct Seam(Group Group, int Index, int Neighbour);

public static class Resizer
{
    public static int PaneMin(Axis axis) => axis == Axis.Row ? 360 : 240;

    // A pair narrower than two panes refuses to resize rather than fight over the remainder.
    public static int PairMin(Axis axis) => 2 * PaneMin(axis);

    // The arrow names the size: Right widens, Left narrows, Down heightens, Up shortens.
    public static bool Step(
        TilingTree tree,
        Node node,
        Direction dir,
        int amount,
        Rect area,
        Gaps gaps,
        int tabBarHeight,
        ConstraintStore minimums)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(minimums);

        if (!tree.Contains(node))
            return false;

        var grow = dir is Direction.Right or Direction.Down;
        if (StepSeam(tree, node, dir, grow, amount, area, gaps, tabBarHeight, minimums))
            return true;

        // A learned minimum outlives the client enforcing it (smaller font, zoom); a client that still
        // refuses overflows and is learned again.
        return !grow
            && Forget(node, dir.ToAxis(), minimums)
            && StepSeam(tree, node, dir, grow, amount, area, gaps, tabBarHeight, minimums);
    }

    public static Seam? FindSeam(TilingTree tree, Node node, Edge edge)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(node);

        var axis = edge is Edge.Left or Edge.Right ? Axis.Row : Axis.Column;
        var before = edge is Edge.Left or Edge.Top;
        for (var current = node; tree.ParentOf(current) is { } parent; current = parent)
        {
            if (parent.Axis != axis)
                continue;
            var index = parent.Children.IndexOf(current);
            if (before && index > 0)
                return new Seam(parent, index, index - 1);
            if (!before && index < parent.Children.Count - 1)
                return new Seam(parent, index, index + 1);
        }

        return null;
    }

    // Moves the seam by at most amount, never taking the shrinking side under the pane limit.
    public static bool MoveSeam(Seam seam, bool grow, int amount)
    {
        var sizes = seam.Group.Sizes;
        if (sizes.Count != seam.Group.Children.Count)
            return false;

        var axis = seam.Group.Axis;
        var shrink = grow ? seam.Neighbour : seam.Index;
        var gain = grow ? seam.Index : seam.Neighbour;
        if (sizes[shrink] + sizes[gain] < PairMin(axis))
            return false;

        // A neighbour already under the limit (left there by a clamp) must not grow back through this seam.
        var take = Math.Max(0, Math.Min(amount, sizes[shrink] - PaneMin(axis)));
        sizes[shrink] -= take;
        sizes[gain] += take;
        return take != 0;
    }

    // Trailing seam first; the leading one is a second chance when the clamp puts the trailing one back.
    private static bool StepSeam(
        TilingTree tree,
        Node node,
        Direction dir,
        bool grow,
        int amount,
        Rect area,
        Gaps gaps,
        int tabBarHeight,
        ConstraintStore minimums)
    {
        Edge[] edges = dir.ToAxis() == Axis.Row ? [Edge.Right, Edge.Left] : [Edge.Bottom, Edge.Top];
        foreach (var edge in edges)
        {
            if (FindSeam(tree, node, edge) is not { } seam)
                continue;

            var was = node.LastRect.Size;
            if (!MoveSeam(seam, grow, amount))
                continue;

            Clamp.Run(tree, area, gaps, minimums, tabBarHeight);
            if (node.LastRect.Size != was)
                return true;
        }

        return false;
    }

    private static bool Forget(Node node, Axis axis, ConstraintStore minimums)
    {
        if (node is not Leaf leaf)
            return false;

        var any = false;
        foreach (var window in leaf.Windows)
            any |= minimums.Forget(window, axis);
        return any;
    }
}

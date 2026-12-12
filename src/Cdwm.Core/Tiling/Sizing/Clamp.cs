using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Sizing;

public readonly record struct ClampResult(bool Changed, bool Infeasible);

public static class Clamp
{
    // Minimums are read against the measured geometry and orientation and lengths depend on each other, so
    // measure+clamp repeats; a layout still moving after this many passes will not settle.
    public const int MaxPasses = 3;

    public static ClampResult Run(TilingTree tree, Rect area, Gaps gaps, IConstraintSource c, int tabBarHeight)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(c);

        tree.Layout(area, gaps);
        var changed = false;
        var infeasible = false;
        for (var pass = 0; pass < MaxPasses; pass++)
        {
            var result = Once(tree.Root, gaps, c, tabBarHeight);
            infeasible = result.Infeasible;
            if (!result.Changed)
                break;
            changed = true;
            tree.Layout(area, gaps);
        }

        return new ClampResult(changed, infeasible);
    }

    // A root that fits both ways means every group fits, because a group's minimum is the sum along its axis
    // and the widest across it.
    public static bool Fits(TilingTree tree, Rect area, Gaps gaps, IConstraintSource c, int tabBarHeight)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(c);
        return KeepsStructure(tree.Root, gaps.Usable(area), new Measure(gaps, c, tabBarHeight, null));
    }

    public static int MinAlong(TilingTree tree, Node node, Axis axis, Gaps gaps, IConstraintSource c, int tabBarHeight)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(c);
        var measure = new Measure(gaps, c, tabBarHeight, Parents(tree.Root));
        return measure.MinAlong(node, axis, measure.NeighboursOf(node));
    }

    public static int MinAlong(Node node, Axis axis, Neighbours neighbours, Gaps gaps, IConstraintSource c, int tabBarHeight)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(c);
        return new Measure(gaps, c, tabBarHeight, null).MinAlong(node, axis, neighbours);
    }

    // One clamp over a measured tree (group LastRect and sizes must match the current layout).
    internal static ClampResult Once(Node? root, Gaps gaps, IConstraintSource c, int tabBarHeight)
    {
        if (root is null)
            return default;

        var measure = new Measure(gaps, c, tabBarHeight, Parents(root));
        var groups = PreOrder(root).OfType<Group>().Where(g => g.Sizes.Count == g.Children.Count).ToList();
        var changed = false;
        var infeasible = false;

        if (!KeepsStructure(root, root.LastRect, measure))
        {
            // Leaves first: a group's minimum depends on its children's orientation.
            for (var k = groups.Count - 1; k >= 0; k--)
            {
                if (TryTurn(groups[k], measure))
                    changed = true;
            }
        }

        foreach (var group in groups)
        {
            var (moved, overflow) = Resize(group, measure);
            changed |= moved;
            infeasible |= overflow;
        }

        return new ClampResult(changed, infeasible);
    }

    private static bool KeepsStructure(Node? root, Rect geometry, Measure measure) =>
        root is not Group ||
        (measure.MinAlong(root, Axis.Row, default) <= geometry.Width &&
         measure.MinAlong(root, Axis.Column, default) <= geometry.Height);

    // Checking only the split axis made two stubborn windows alternate orientation on every pass.
    private static bool FitsAlong(Group group, Axis axis, Measure measure)
    {
        var neighbours = measure.NeighboursOf(group);
        var cross = axis.Other();
        var count = group.Children.Count;
        var sum = 0;
        var widest = 0;
        for (var i = 0; i < count; i++)
        {
            var childNeighbours = neighbours.Within(axis, i, count);
            sum += measure.MinAlong(group.Children[i], axis, childNeighbours);
            widest = Math.Max(widest, measure.MinAlong(group.Children[i], cross, childNeighbours));
        }

        return sum <= group.LastRect.Extent(axis) && widest <= group.LastRect.Extent(cross);
    }

    private static bool TryTurn(Group group, Measure measure)
    {
        var axis = group.Axis;
        var other = axis.Other();
        if (FitsAlong(group, axis, measure) || !FitsAlong(group, other, measure))
            return false;

        var from = group.LastRect.Extent(axis);
        var to = group.LastRect.Extent(other);
        var sizes = group.Sizes;
        if (from > 0)
        {
            for (var i = 0; i < sizes.Count; i++)
                sizes[i] = Round((double)sizes[i] / from * to);
        }

        if (sizes.Count > 0)
            sizes[^1] += to - sizes.Sum();
        group.Axis = other;
        return true;
    }

    private static (bool Changed, bool Infeasible) Resize(Group group, Measure measure)
    {
        var axis = group.Axis;
        var count = group.Children.Count;
        var neighbours = measure.NeighboursOf(group);
        var need = new int[count];
        for (var i = 0; i < count; i++)
            need[i] = measure.MinAlong(group.Children[i], axis, neighbours.Within(axis, i, count));

        var sizes = group.Sizes;
        var total = sizes.Sum();
        var want = need.Sum();
        if (want <= 0 || total <= 0)
            return (false, false);

        var changed = false;
        if (want >= total)
        {
            var used = 0;
            for (var i = 0; i < count - 1; i++)
            {
                var share = Round((double)total * need[i] / want);
                changed |= share != sizes[i];
                sizes[i] = share;
                used += share;
            }

            changed |= sizes[^1] != total - used;
            sizes[^1] = total - used;
            return (changed, true);
        }

        while (true)
        {
            int lo = -1, hi = -1;
            for (var i = 0; i < count; i++)
            {
                if (sizes[i] < need[i] && (lo < 0 || need[i] - sizes[i] > need[lo] - sizes[lo]))
                    lo = i;
                if (sizes[i] > need[i] && (hi < 0 || sizes[i] - need[i] > sizes[hi] - need[hi]))
                    hi = i;
            }

            if (lo < 0 || hi < 0)
                break;
            var take = Math.Min(need[lo] - sizes[lo], sizes[hi] - need[hi]);
            sizes[lo] += take;
            sizes[hi] -= take;
            changed = true;
        }

        return (changed, false);
    }

    private static IEnumerable<Node> PreOrder(Node root)
    {
        var pending = new Stack<Node>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            yield return node;
            if (node is Group group)
            {
                for (var i = group.Children.Count - 1; i >= 0; i--)
                    pending.Push(group.Children[i]);
            }
        }
    }

    private static Dictionary<Node, Group> Parents(Node? root)
    {
        var parents = new Dictionary<Node, Group>(ReferenceEqualityComparer.Instance);
        if (root is null)
            return parents;
        foreach (var group in PreOrder(root).OfType<Group>())
        {
            foreach (var child in group.Children)
                parents[child] = group;
        }

        return parents;
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private sealed class Measure(Gaps gaps, IConstraintSource constraints, int tabBarHeight, Dictionary<Node, Group>? parents)
    {
        // Read live: a turned ancestor changes which sides of a node face a neighbour.
        public Neighbours NeighboursOf(Node node)
        {
            if (parents is null)
                return default;

            var path = new List<(Group Parent, int Index)>();
            for (var current = node; parents.TryGetValue(current, out var parent); current = parent)
                path.Add((parent, parent.Children.IndexOf(current)));

            var neighbours = default(Neighbours);
            for (var i = path.Count - 1; i >= 0; i--)
            {
                var (parent, index) = path[i];
                neighbours = neighbours.Within(parent.Axis, index, parent.Children.Count);
            }

            return neighbours;
        }

        public int MinAlong(Node node, Axis axis, Neighbours neighbours)
        {
            switch (node)
            {
                case Group group:
                    var count = group.Children.Count;
                    var sum = 0;
                    var max = 0;
                    for (var i = 0; i < count; i++)
                    {
                        var value = MinAlong(group.Children[i], axis, neighbours.Within(group.Axis, i, count));
                        sum += value;
                        max = Math.Max(max, value);
                    }

                    return group.Axis == axis ? sum : max;

                case Leaf leaf:
                    // The floor holds even when the window declares less: smaller slots are unusable.
                    var min = SizeConstraints.Floor.Along(axis);
                    foreach (var window in leaf.Windows)
                        min = Math.Max(min, constraints.Of(window).KnownMin.Along(axis));
                    if (leaf.IsStack && axis == Axis.Column)
                        min += Math.Max(0, tabBarHeight);
                    return min + gaps.LeafInsetAlong(axis, neighbours);

                default:
                    return 0;
            }
        }
    }
}

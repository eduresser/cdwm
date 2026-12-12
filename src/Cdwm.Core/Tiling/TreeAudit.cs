using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

public sealed record TreeAuditResult(bool Changed, IReadOnlyList<WindowId> Orphans);

public static class TreeAudit
{
    public static TreeAuditResult Run(TilingTree tree, ISet<WindowId> alive)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(alive);

        var seen = new HashSet<WindowId>();
        var changed = false;
        if (tree.Root is { } root)
        {
            var cleaned = Clean(root, alive, seen, ref changed);
            if (!ReferenceEquals(cleaned, root))
                tree.Root = cleaned;
        }

        var orphans = alive.Where(window => !seen.Contains(window)).ToList();
        return new TreeAuditResult(changed, orphans);
    }

    // Children are visited in order, so a duplicated window keeps its first leaf in pre-order.
    private static Node? Clean(Node node, ISet<WindowId> alive, HashSet<WindowId> seen, ref bool changed) =>
        node switch
        {
            Leaf { Stack: { } stack } leaf => CleanStack(leaf, stack, alive, seen, ref changed),
            Leaf leaf => CleanLeaf(leaf, alive, seen, ref changed),
            Group group => CleanGroup(group, alive, seen, ref changed),
            _ => node,
        };

    private static Leaf? CleanLeaf(Leaf leaf, ISet<WindowId> alive, HashSet<WindowId> seen, ref bool changed)
    {
        // An empty leaf is a drag placeholder; the drag session owns it and removes it when the drag ends.
        if (leaf.Window is null)
            return leaf;

        if (leaf.Window is { } window && alive.Contains(window) && seen.Add(window))
            return leaf;

        changed = true;
        return null;
    }

    private static Leaf? CleanStack(Leaf leaf, Stack stack, ISet<WindowId> alive, HashSet<WindowId> seen, ref bool changed)
    {
        var active = stack.ActiveWindow;
        var removedBeforeActive = 0;
        for (var i = 0; i < stack.Windows.Count;)
        {
            var window = stack.Windows[i];
            if (alive.Contains(window) && seen.Add(window))
            {
                i++;
                continue;
            }

            stack.Windows.RemoveAt(i);
            if (i < stack.Active)
                removedBeforeActive++;
            changed = true;
        }

        if (stack.Windows.Count == 0)
            return null;

        var index = active is { } kept ? stack.Windows.IndexOf(kept) : -1;
        var repaired = index >= 0 ? index : Math.Clamp(stack.Active - removedBeforeActive, 0, stack.Windows.Count - 1);
        if (repaired != stack.Active)
        {
            stack.Active = repaired;
            changed = true;
        }

        return leaf;
    }

    private static Node? CleanGroup(Group group, ISet<WindowId> alive, HashSet<WindowId> seen, ref bool changed)
    {
        var sizesValid = group.Sizes.Count == group.Children.Count;
        var length = group.Sizes.Sum();
        if (length <= 0)
            length = group.LastRect.Extent(group.Axis);

        for (var i = 0; i < group.Children.Count;)
        {
            var child = group.Children[i];
            var cleaned = Clean(child, alive, seen, ref changed);
            if (cleaned is null)
            {
                group.Children.RemoveAt(i);
                group.FocusPath.RemoveAll(entry => ReferenceEquals(entry, child));
                if (sizesValid && group.Sizes.Count > 0)
                    SizeVector.RemoveAt(group.Sizes, i);
                continue;
            }

            if (!ReferenceEquals(cleaned, child))
            {
                group.Children[i] = cleaned;
                for (var f = 0; f < group.FocusPath.Count; f++)
                {
                    if (ReferenceEquals(group.FocusPath[f], child))
                        group.FocusPath[f] = cleaned;
                }
            }

            i++;
        }

        var stale = group.FocusPath.RemoveAll(entry => !group.Children.Contains(entry, ReferenceEqualityComparer.Instance));
        if (stale > 0)
            changed = true;

        if (group.Children.Count == 0)
        {
            changed = true;
            return null;
        }

        if (!sizesValid || group.Sizes.Count != group.Children.Count)
        {
            group.Sizes.Clear();
            group.Sizes.AddRange(SizeVector.Even(Math.Max(length, 0), group.Children.Count));
            changed = true;
        }

        if (group.Children.Count == 1)
        {
            changed = true;
            return group.Children[0];
        }

        return group;
    }
}

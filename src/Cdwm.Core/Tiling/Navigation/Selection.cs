namespace Cdwm.Core.Tiling.Navigation;

// The focused window is the most recent entry of the space's focus history; a floating one has no node.
public static class Selection
{
    // Returns the newly selected group, or null when nothing changed.
    public static Node? FocusOut(Space space)
    {
        DropStale(space);
        var current = space.Selection ?? FocusedLeaf(space);
        if (current is null || space.Tree.ParentOf(current) is not { } parent)
            return null;

        parent.FocusPath.RemoveAll(entry => ReferenceEquals(entry, current));
        parent.FocusPath.Add(current);
        space.Selection = parent;
        return parent;
    }

    // Returns the group that is now selected or the leaf whose window must be focused; null when nothing changed.
    public static Node? FocusIn(Space space)
    {
        DropStale(space);
        if (space.Selection is not Group group || group.Children.Count == 0)
            return null;

        var next = Remembered(group) ?? group.Children[0];
        space.Selection = next as Group;
        return next;
    }

    public static void Clear(Space space) => space.Selection = null;

    private static Node? Remembered(Group group)
    {
        for (var i = group.FocusPath.Count - 1; i >= 0; i--)
        {
            var entry = group.FocusPath[i];
            if (group.Children.Contains(entry, ReferenceEqualityComparer.Instance))
                return entry;
        }

        return null;
    }

    private static Leaf? FocusedLeaf(Space space) =>
        space.Focus.Count == 0 ? null : space.Tree.LeafOf(space.Focus.Windows[0]);

    private static void DropStale(Space space)
    {
        if (space.Selection is { } selected && !space.Tree.Contains(selected))
            space.Selection = null;
    }
}

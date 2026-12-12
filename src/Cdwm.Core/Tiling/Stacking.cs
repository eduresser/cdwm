using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

public static class Stacking
{
    // Returns the leaf to focus afterwards.
    public static Leaf Toggle(TilingTree tree, Leaf focused, Rect area) =>
        focused.IsStack ? Unstack(tree, focused, area) : StackOne(focused);

    public static Leaf? Dissolve(TilingTree tree, Leaf focused, Rect area) =>
        focused.IsStack ? Unstack(tree, focused, area) : null;

    public static bool SetActive(Leaf leaf, int index)
    {
        if (leaf.Stack is not { } stack || index < 0 || index >= stack.Windows.Count)
            return false;

        stack.Active = index;
        return true;
    }

    // The index stays put, so the tab after a removed one becomes visible.
    public static bool RemoveMember(Stack stack, WindowId window)
    {
        var member = stack.Windows.IndexOf(window);
        if (member < 0)
            return false;

        stack.Windows.RemoveAt(member);
        stack.Active = Math.Clamp(stack.Active, 0, Math.Max(stack.Windows.Count - 1, 0));
        return true;
    }

    private static Leaf StackOne(Leaf leaf)
    {
        if (leaf.Window is { } window)
        {
            leaf.Stack = new Stack([window]);
            leaf.Window = null;
        }

        return leaf;
    }

    // Each further tab splits the one placed before it, so the windows spiral inside the old slot.
    private static Leaf Unstack(TilingTree tree, Leaf leaf, Rect area)
    {
        var stack = leaf.Stack!;
        var windows = stack.Windows.ToList();
        var shown = stack.ActiveWindow;
        leaf.Stack = null;
        leaf.Window = windows[0];
        if (windows.Count == 1)
            return leaf;

        var outside = tree.ParentOf(leaf);
        var previous = windows[0];
        foreach (var window in windows.Skip(1))
        {
            tree.Insert(window, previous, area);
            var group = tree.ParentOf(tree.LeafOf(window)!)!;
            // Later splits read the aspect of the half just created, not of the whole old slot.
            TreeLayout.Compute(group, group.LastRect, new Gaps(0, 0));
            previous = window;
        }

        var result = tree.ParentOf(leaf)!;
        while (tree.ParentOf(result) is { } outer && !ReferenceEquals(outer, outside))
            result = outer;

        var target = shown is { } active && tree.LeafOf(active) is { } found ? found : leaf;
        RememberPath(tree, result, target);
        return target;
    }

    private static void RememberPath(TilingTree tree, Group top, Node target)
    {
        var child = target;
        while (tree.ParentOf(child) is { } parent)
        {
            parent.FocusPath.RemoveAll(entry => ReferenceEquals(entry, child));
            parent.FocusPath.Add(child);
            if (ReferenceEquals(parent, top))
                return;
            child = parent;
        }
    }
}

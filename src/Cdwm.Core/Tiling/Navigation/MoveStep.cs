using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Navigation;

public enum MoveStepKind
{
    Done,
    Further,
    None,
    ShiftFocus,
}

public readonly record struct MoveStepResult(MoveStepKind Kind, WindowId? Focus = null)
{
    public static MoveStepResult Done => new(MoveStepKind.Done);

    public static MoveStepResult Further => new(MoveStepKind.Further);

    public static MoveStepResult None => new(MoveStepKind.None);

    public static MoveStepResult ShiftFocus(WindowId window) => new(MoveStepKind.ShiftFocus, window);
}

// One step of cosmic's move_current_node; the node is a window, a stack or a selected group.
public static class MoveStep
{
    public static MoveStepResult Apply(TilingTree tree, Node node, Direction dir)
    {
        if (!tree.Contains(node))
            return MoveStepResult.None;

        // A stack of one travels like a plain window.
        if (node is Leaf { Stack: { Windows.Count: > 1 } stack } stackLeaf)
            return MoveTab(tree, stackLeaf, stack, dir);

        if (tree.ParentOf(node) is not { } ogParent)
            return MoveStepResult.Further;

        var axis = dir.ToAxis();
        var before = dir.IsBefore();
        Node child = node;
        var parent = ogParent;
        while (parent is not null)
        {
            var index = parent.Children.IndexOf(child);

            if (parent.Axis != axis)
            {
                Detach(ogParent, node);
                tree.Replace(parent, before
                    ? Group.Pair(axis, node, parent, parent.LastRect)
                    : Group.Pair(axis, parent, node, parent.LastRect));
                Collapse(tree, ogParent);
                return MoveStepResult.Done;
            }

            if (!ReferenceEquals(child, node))
            {
                Detach(ogParent, node);
                // cosmic adds the size at the neighbour's index even when the node lands after it, so the
                // neighbour got the new share; the size goes where the node actually lands.
                InsertChild(parent, before ? index : index + 1, node);
                Collapse(tree, ogParent);
                return MoveStepResult.Done;
            }

            var nextIndex = before ? index - 1 : index + 1;
            if (nextIndex >= 0 && nextIndex < parent.Children.Count)
                return MoveBesideNeighbour(tree, parent, node, index, nextIndex, dir);

            child = parent;
            parent = tree.ParentOf(parent);
        }

        return MoveStepResult.Further;
    }

    private static MoveStepResult MoveBesideNeighbour(
        TilingTree tree, Group parent, Node node, int index, int nextIndex, Direction dir)
    {
        var next = parent.Children[nextIndex];
        var axis = dir.ToAxis();
        var before = dir.IsBefore();
        var pair = parent.Children.Count == 2;

        if (pair && next is Leaf { Stack: { } target } && node is Leaf { IsStack: false, Window: { } window })
        {
            Detach(parent, node);
            var tab = dir == Direction.Right ? 0 : target.Windows.Count;
            target.Windows.Insert(tab, window);
            target.Active = tab;
            Collapse(tree, parent);
            return MoveStepResult.ShiftFocus(window);
        }

        if (pair && next is Group group)
        {
            Detach(parent, node);
            MoveInto(tree, group, node, dir);
            Collapse(tree, parent);
            return MoveStepResult.Done;
        }

        if (pair)
        {
            (parent.Children[index], parent.Children[nextIndex]) = (parent.Children[nextIndex], parent.Children[index]);
            if (parent.Sizes.Count == 2)
                (parent.Sizes[index], parent.Sizes[nextIndex]) = (parent.Sizes[nextIndex], parent.Sizes[index]);
            return MoveStepResult.Done;
        }

        // Nothing reorders yet: the node shares the neighbour's slot and passes it on the next step.
        Detach(parent, node);
        tree.Replace(next, before
            ? Group.Pair(axis, next, node, next.LastRect)
            : Group.Pair(axis, node, next, next.LastRect));
        return MoveStepResult.Done;
    }

    private static void MoveInto(TilingTree tree, Group group, Node node, Direction dir)
    {
        var axis = dir.ToAxis();
        var before = dir.IsBefore();
        var count = group.Children.Count;

        if (group.Axis == axis)
        {
            InsertChild(group, before ? count : 0, node);
            return;
        }

        if (count % 2 == 0)
        {
            InsertChild(group, count / 2, node);
            return;
        }

        var middle = group.Children[count / 2];
        tree.Replace(middle, before
            ? Group.Pair(axis, middle, node, middle.LastRect)
            : Group.Pair(axis, node, middle, middle.LastRect));
    }

    private static MoveStepResult MoveTab(TilingTree tree, Leaf leaf, Stack stack, Direction dir)
    {
        var active = Math.Clamp(stack.Active, 0, stack.Windows.Count - 1);
        var next = dir switch
        {
            Direction.Left when active > 0 => active - 1,
            Direction.Right when active + 1 < stack.Windows.Count => active + 1,
            _ => -1,
        };

        if (next >= 0)
        {
            (stack.Windows[active], stack.Windows[next]) = (stack.Windows[next], stack.Windows[active]);
            stack.Active = next;
            return MoveStepResult.Done;
        }

        var window = stack.Windows[active];
        Stacking.RemoveMember(stack, window);
        var detached = new Leaf(window);
        tree.Replace(leaf, dir.IsBefore()
            ? Group.Pair(dir.ToAxis(), detached, leaf, leaf.LastRect)
            : Group.Pair(dir.ToAxis(), leaf, detached, leaf.LastRect));
        return MoveStepResult.ShiftFocus(window);
    }

    private static void Detach(Group parent, Node node)
    {
        var index = parent.Children.IndexOf(node);
        var count = parent.Children.Count;
        parent.Children.RemoveAt(index);
        parent.FocusPath.RemoveAll(entry => ReferenceEquals(entry, node));
        if (parent.Sizes.Count == count)
            SizeVector.RemoveAt(parent.Sizes, index);
        else
            ResetEven(parent);
    }

    private static void InsertChild(Group group, int index, Node node)
    {
        var matched = group.Sizes.Count == group.Children.Count;
        group.Children.Insert(index, node);
        if (matched)
            SizeVector.AddAt(group.Sizes, index);
        else
            ResetEven(group);
    }

    // cosmic leaves one-child groups to its next layout pass; this tree's layout does not flatten them.
    private static void Collapse(TilingTree tree, Group group)
    {
        if (group.Children.Count == 1 && tree.Contains(group))
            tree.Replace(group, group.Children[0]);
    }

    private static void ResetEven(Group group)
    {
        var sizes = group.Children.Count == 0 ? new List<int>() : SizeVector.Even(group.Sizes.Sum(), group.Children.Count);
        group.Sizes.Clear();
        group.Sizes.AddRange(sizes);
    }
}

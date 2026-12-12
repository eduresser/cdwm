using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.DragDrop;

internal enum LiveKind
{
    InitialPlaceholder,
    WindowStack,
    WindowSplit,
    GroupEdge,
    GroupInterior,
}

// A frozen zone mapped back onto the live tree, which previews may have reshaped since the capture.
internal sealed record LiveZone(LiveKind Kind, Node Node, Direction Direction = default, int Index = 0);

internal static class DropPlacement
{
    public static Leaf NewPlaceholder() => new(default(WindowId)) { Window = null };

    public static bool IsPlaceholder(Node node) => node is Leaf { Window: null, Stack: null };

    // The frozen node of a group the drag dissolved stands for its surviving child.
    public static Node? LiveNode(TilingTree tree, FrozenNode? frozen, Leaf grabbed)
    {
        if (frozen is null)
            return null;
        if (tree.Contains(frozen.Live))
            return frozen.Live;

        var rest = frozen.Children.Where(c => !ReferenceEquals(c.Live, grabbed)).ToList();
        return rest.Count == 1 ? LiveNode(tree, rest[0], grabbed) : null;
    }

    public static LiveZone? Resolve(TilingTree tree, DropZone zone, Leaf grabbed)
    {
        switch (zone)
        {
            case DropZone.InitialPlaceholder initial:
                return ReferenceEquals(initial.Node.Live, grabbed) && RestoreGrabbed(tree, initial.Node, grabbed)
                    ? new LiveZone(LiveKind.InitialPlaceholder, grabbed)
                    : null;

            case DropZone.GroupEdge edge:
                return LiveNode(tree, edge.Group, grabbed) switch
                {
                    null => null,
                    Group group => new LiveZone(LiveKind.GroupEdge, group, edge.Direction),
                    var node => new LiveZone(LiveKind.WindowSplit, node, edge.Direction),
                };

            case DropZone.GroupInterior interior:
            {
                if (LiveNode(tree, interior.Group, grabbed) is not Group group || !ReferenceEquals(group, interior.Group.Live))
                    return null;

                var index = -1;
                for (var i = 0; i <= interior.Index && i < interior.Group.Children.Count; i++)
                {
                    if (ReferenceEquals(tree.ParentOf(interior.Group.Children[i].Live), group))
                        index++;
                }

                return new LiveZone(LiveKind.GroupInterior, group, Index: index);
            }

            case DropZone.WindowStack stack:
                return LiveNode(tree, stack.Node, grabbed) is Leaf leaf && !IsPlaceholder(leaf)
                    ? new LiveZone(LiveKind.WindowStack, leaf)
                    : null;

            case DropZone.WindowSplit split:
                return LiveNode(tree, split.Node, grabbed) is Leaf target && !IsPlaceholder(target)
                    ? new LiveZone(LiveKind.WindowSplit, target, split.Direction)
                    : null;

            default:
                return null;
        }
    }

    // Puts the grabbed slot back where it was, with the sizes its parent had.
    public static bool RestoreGrabbed(TilingTree tree, FrozenNode frozen, Leaf grabbed)
    {
        if (tree.Contains(grabbed))
            return true;

        var parent = frozen.Parent;
        if (parent is null)
        {
            if (tree.Root is not null)
                return false;
            tree.Root = grabbed;
            return true;
        }

        var index = IndexOf(parent, frozen);
        Group group;
        if (tree.Contains(parent.Live) && parent.Live is Group live && live.Sizes.Count == parent.Children.Count - 1
            && live.Children.Count == live.Sizes.Count)
        {
            group = live;
            var at = Math.Min(index, group.Children.Count);
            SizeVector.AddAt(group.Sizes, at);
            group.Children.Insert(at, grabbed);
        }
        else
        {
            if (parent.Children.Count != 2 || LiveNode(tree, parent.Children[index == 0 ? 1 : 0], grabbed) is not { } other)
                return false;

            group = index == 0
                ? Group.Pair(parent.Axis, grabbed, other, parent.Rect)
                : Group.Pair(parent.Axis, other, grabbed, parent.Rect);
            tree.Replace(other, group);
        }

        if (group.Sizes.Count == parent.Sizes.Count)
        {
            group.Sizes.Clear();
            group.Sizes.AddRange(parent.Sizes);
        }

        return true;
    }

    // Inserts the drop slot into the live tree as a dropped window would be.
    public static void Drop(TilingTree tree, Leaf incoming, LiveZone zone)
    {
        switch (zone.Kind)
        {
            case LiveKind.GroupEdge:
            {
                var group = (Group)zone.Node;
                var axis = zone.Direction.ToAxis();
                var first = zone.Direction.IsBefore();
                if (group.Axis != axis)
                {
                    Wrap(tree, group, incoming, axis, first);
                    return;
                }

                InsertChild(group, incoming, first ? 0 : group.Children.Count);
                return;
            }

            case LiveKind.GroupInterior:
            {
                var group = (Group)zone.Node;
                // Clamped: the index was computed against a layout that may have changed during the dwell.
                InsertChild(group, incoming, Math.Min(group.Children.Count, zone.Index + 1));
                return;
            }

            case LiveKind.WindowSplit:
                Wrap(tree, zone.Node, incoming, zone.Direction.ToAxis(), zone.Direction.IsBefore());
                return;

            default:
                throw new ArgumentOutOfRangeException(nameof(zone), zone.Kind, "Zone does not insert a slot.");
        }
    }

    public static void Unmap(TilingTree tree, Node node)
    {
        if (tree.Contains(node))
            tree.RemoveNode(node);
    }

    private static void Wrap(TilingTree tree, Node target, Leaf incoming, Axis axis, bool first)
    {
        var slot = target.LastRect;
        var group = first ? Group.Pair(axis, incoming, target, slot) : Group.Pair(axis, target, incoming, slot);
        tree.Replace(target, group);
    }

    private static void InsertChild(Group group, Node child, int index)
    {
        if (group.Sizes.Count != group.Children.Count)
        {
            var length = group.Sizes.Sum();
            group.Sizes.Clear();
            group.Sizes.AddRange(SizeVector.Even(length > 0 ? length : group.LastRect.Extent(group.Axis), group.Children.Count));
        }

        SizeVector.AddAt(group.Sizes, index);
        group.Children.Insert(index, child);
    }

    private static int IndexOf(FrozenNode parent, FrozenNode child)
    {
        for (var i = 0; i < parent.Children.Count; i++)
        {
            if (ReferenceEquals(parent.Children[i], child))
                return i;
        }

        return -1;
    }
}

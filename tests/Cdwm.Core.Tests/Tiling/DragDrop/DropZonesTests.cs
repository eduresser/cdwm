using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.DragDrop;

namespace Cdwm.Core.Tests.Tiling.DragDrop;

public class DropZonesTests
{
    private static readonly Gaps NoGaps = new(0, 0);

    private static Rect? NotDrawn(WindowId _) => null;

    private static (TilingTree Tree, FrozenTree Frozen) Single(Rect area, Func<WindowId, Rect?>? drawn = null)
    {
        var tree = new TilingTree(default, new Leaf(new WindowId(1)));
        tree.Layout(area, NoGaps);
        return (tree, FrozenTree.Capture(tree, drawn ?? NotDrawn));
    }

    private static (TilingTree Tree, Group Root) Row(Rect area, Gaps gaps, params Node[] children)
    {
        var root = new Group(Axis.Row, children, SizeVector.Even(area.Width, children.Length)) { LastRect = area };
        var tree = new TilingTree(default, root);
        tree.Layout(area, gaps);
        return (tree, root);
    }

    [Fact]
    public void Lone_window_stacks_in_its_middle_and_splits_toward_the_nearest_edge_as_a_fraction()
    {
        var (_, frozen) = Single(new Rect(0, 0, 900, 600));
        var window = frozen.Root!;

        Assert.Equal(new DropZone.WindowStack(window), DropZones.ZoneAt(frozen, new Point(450, 300), null));
        Assert.Equal(new DropZone.WindowSplit(window, Direction.Left), DropZones.ZoneAt(frozen, new Point(10, 300), null));
        Assert.Equal(new DropZone.WindowSplit(window, Direction.Down), DropZones.ZoneAt(frozen, new Point(450, 590), null));
        Assert.Equal(new DropZone.WindowSplit(window, Direction.Up), DropZones.ZoneAt(frozen, new Point(90, 60), null));
    }

    [Fact]
    public void Group_edge_band_is_32_px_and_80_px_while_held()
    {
        var left = new Leaf(new WindowId(1));
        var (tree, root) = Row(new Rect(0, 0, 1000, 500), NoGaps, left, new Leaf(new WindowId(2)));
        var frozen = FrozenTree.Capture(tree, NotDrawn);
        var group = frozen.Find(root)!;
        var leftWindow = frozen.Find(left)!;
        var heldLeft = new DropZone.GroupEdge(group, Direction.Left);

        Assert.Equal(heldLeft, DropZones.ZoneAt(frozen, new Point(20, 250), null));
        Assert.Equal(heldLeft, DropZones.ZoneAt(frozen, new Point(60, 250), heldLeft));
        Assert.Equal(new DropZone.WindowSplit(leftWindow, Direction.Left), DropZones.ZoneAt(frozen, new Point(60, 250), null));
        Assert.Equal(new DropZone.WindowSplit(leftWindow, Direction.Left),
            DropZones.ZoneAt(frozen, new Point(60, 250), new DropZone.GroupEdge(group, Direction.Right)));
        Assert.Equal(heldLeft, DropZones.ZoneAt(frozen, new Point(5, 5), null));
        Assert.Equal(new DropZone.GroupEdge(group, Direction.Right), DropZones.ZoneAt(frozen, new Point(990, 250), null));
        Assert.Equal(new DropZone.GroupEdge(group, Direction.Up), DropZones.ZoneAt(frozen, new Point(500, 5), null));
        Assert.Equal(new DropZone.GroupEdge(group, Direction.Down), DropZones.ZoneAt(frozen, new Point(500, 495), null));
    }

    [Fact]
    public void Pointer_in_a_gap_between_children_is_the_interior_before_the_next_child()
    {
        var (tree, root) = Row(new Rect(0, 0, 2000, 1000), new Gaps(24, 0),
            new Leaf(new WindowId(1)), new Leaf(new WindowId(2)), new Leaf(new WindowId(3)));
        var frozen = FrozenTree.Capture(tree, NotDrawn);
        var group = frozen.Find(root)!;
        var a = group.Children[0].Rect;
        var b = group.Children[1].Rect;
        var c = group.Children[2].Rect;

        Assert.Equal(new DropZone.GroupInterior(group, 0), DropZones.ZoneAt(frozen, new Point(a.Right + 1, 500), null));
        Assert.Equal(new DropZone.GroupInterior(group, 1), DropZones.ZoneAt(frozen, new Point(b.Right + 1, 500), null));
        Assert.True(c.X > b.Right + 1);
    }

    [Fact]
    public void Original_slot_and_outside_the_tree_resolve_to_the_initial_zones()
    {
        var placeholder = new Leaf(new WindowId(1)) { Window = null };
        var (tree, _) = Row(new Rect(100, 0, 1000, 500), NoGaps, placeholder, new Leaf(new WindowId(2)));
        var frozen = FrozenTree.Capture(tree, NotDrawn);

        Assert.Equal(new DropZone.InitialPlaceholder(frozen.Find(placeholder)!),
            DropZones.ZoneAt(frozen, new Point(300, 250), null));
        Assert.Equal(DropZone.Initial, DropZones.ZoneAt(frozen, new Point(50, 250), null));
        Assert.Equal(DropZone.Initial, DropZones.ZoneAt(FrozenTree.Capture(new TilingTree(), NotDrawn), new Point(0, 0), null));
    }

    [Fact]
    public void Overflowing_window_is_measured_where_it_is_drawn_but_stack_members_are_not()
    {
        var (_, frozen) = Single(new Rect(0, 0, 500, 600), _ => new Rect(0, 0, 800, 600));
        Assert.Equal(new DropZone.WindowSplit(frozen.Root!, Direction.Left), DropZones.ZoneAt(frozen, new Point(200, 300), null));

        var stackTree = new TilingTree(default, new Leaf(new Stack([new WindowId(1), new WindowId(2)])));
        stackTree.Layout(new Rect(0, 0, 500, 600), NoGaps);
        var stacked = FrozenTree.Capture(stackTree, _ => new Rect(0, 0, 800, 600));
        Assert.Equal(new DropZone.WindowStack(stacked.Root!), DropZones.ZoneAt(stacked, new Point(200, 300), null));
    }

    [Fact]
    public void Group_holding_a_drop_slot_reports_through_its_first_window()
    {
        var first = new Leaf(new WindowId(1));
        var drop = new Leaf(new WindowId(9)) { Window = null };
        var (tree, _) = Row(new Rect(0, 0, 1500, 600), NoGaps, first, new Leaf(new WindowId(2)), drop);
        var frozen = FrozenTree.Capture(tree, NotDrawn, drop);

        Assert.Equal(new DropZone.WindowStack(frozen.Find(first)!), DropZones.ZoneAt(frozen, new Point(750, 300), null));
    }

    [Fact]
    public void Frozen_tree_goes_stale_only_when_the_set_of_windows_changes()
    {
        var a = new Leaf(new WindowId(1));
        var b = new Leaf(new WindowId(2));
        var (tree, root) = Row(new Rect(0, 0, 1000, 500), NoGaps, a, b);
        var frozen = FrozenTree.Capture(tree, NotDrawn);

        root.Children.Reverse();
        Assert.False(frozen.IsStaleFor(tree));

        tree.Insert(new WindowId(3), new WindowId(1), new Rect(0, 0, 1000, 500));
        Assert.True(frozen.IsStaleFor(tree));
    }
}

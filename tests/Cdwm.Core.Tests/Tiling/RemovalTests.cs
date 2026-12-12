using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;

namespace Cdwm.Core.Tests.Tiling;

public class RemovalTests
{
    private static readonly Rect Area = new(0, 0, 2000, 1000);
    private static readonly Gaps NoGaps = new(0, 0);
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);
    private static readonly WindowId D = new(4);

    [Fact]
    public void Removing_from_a_group_of_three_shares_the_freed_size_proportionally()
    {
        var row = new Group(Axis.Row, [new Leaf(A), new Leaf(B), new Leaf(C)], [400, 600, 1000]);
        var tree = new TilingTree(default, row);

        tree.Remove(B);

        Assert.Equal([A, C], tree.Windows);
        Assert.Equal([571, 1429], row.Sizes);
    }

    [Fact]
    public void Removing_from_a_pair_puts_the_survivor_at_the_group_index_with_the_group_size()
    {
        var survivor = new Group(Axis.Column, [new Leaf(C), new Leaf(D)], [500, 500]);
        var pair = new Group(Axis.Row, [new Leaf(A), survivor], [700, 800]);
        var x = new Leaf(new WindowId(10));
        var y = new Leaf(new WindowId(11));
        var root = new Group(Axis.Row, [x, pair, y], [200, 1500, 300]);
        var tree = new TilingTree(default, root);

        var memory = tree.Remove(A);

        Assert.Equal([x, survivor, y], root.Children);
        Assert.Equal([200, 1500, 300], root.Sizes);
        Assert.Null(memory.Parent);
        Assert.Equal(C, memory.Sibling);
    }

    [Fact]
    public void Restore_returns_to_the_surviving_parent_at_its_index_with_saved_sizes_rescaled()
    {
        var row = new Group(Axis.Row, [new Leaf(A), new Leaf(B), new Leaf(C)], [400, 600, 1000]);
        var tree = new TilingTree(default, row);
        var memory = tree.Remove(B);
        var wider = Area with { Width = 3000 };
        tree.Layout(wider, NoGaps);

        tree.Restore(B, memory, A, wider);

        Assert.Same(row, tree.Root);
        Assert.Equal([A, B, C], tree.Windows);
        Assert.Equal([600, 900, 1500], row.Sizes);
    }

    [Fact]
    public void Restore_recreates_the_group_around_the_remembered_sibling_when_the_parent_dissolved()
    {
        var pair = new Group(Axis.Row, [new Leaf(A), new Leaf(B)], [700, 1300]);
        var root = new Group(Axis.Column, [new Leaf(C), pair], [500, 500]);
        var tree = new TilingTree(default, root);
        var memory = tree.Remove(A);
        tree.Layout(Area, NoGaps);

        tree.Restore(A, memory, C, Area);
        var rects = tree.Layout(Area, NoGaps).ToDictionary(p => p.Leaf.Window!.Value, p => p.Rect);

        var recreated = Assert.IsType<Group>(root.Children[1]);
        Assert.Equal(Axis.Row, recreated.Axis);
        Assert.Equal([A, B], recreated.Windows);
        Assert.Equal([700, 1300], recreated.Sizes);
        Assert.Equal(new Rect(0, 500, 700, 500), rects[A]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Restore_falls_back_to_a_fresh_insertion_when_parent_and_sibling_are_gone(bool siblingInOtherSpace)
    {
        var home = new SpaceKey(Guid.NewGuid(), "DISPLAY1");
        var other = new SpaceKey(Guid.NewGuid(), "DISPLAY2");
        var origin = new TilingTree(home, Group.Pair(Axis.Row, new Leaf(A), new Leaf(B), Area));
        var memory = origin.Remove(A);

        TilingTree target;
        if (siblingInOtherSpace)
        {
            target = new TilingTree(other, Group.Pair(Axis.Row, new Leaf(B), new Leaf(C), Area));
        }
        else
        {
            origin.Remove(B);
            origin.Insert(C, null, Area);
            target = origin;
        }

        target.Layout(Area, NoGaps);

        target.Restore(A, memory, C, Area);

        var split = Assert.IsType<Group>(target.ParentOf(target.LeafOf(A)!));
        Assert.Equal([C, A], split.Windows);
        Assert.Equal(siblingInOtherSpace ? Axis.Column : Axis.Row, split.Axis);
    }
}

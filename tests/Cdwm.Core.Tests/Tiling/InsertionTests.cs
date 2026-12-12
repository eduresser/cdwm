using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;

namespace Cdwm.Core.Tests.Tiling;

public class InsertionTests
{
    private static readonly Rect Screen = new(0, 0, 1920, 1080);
    private static readonly Gaps NoGaps = new(0, 0);
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);

    [Theory]
    [InlineData(1920, 1080, Axis.Row, 960, 0, 960, 540)]
    [InlineData(800, 2000, Axis.Column, 0, 500, 800, 500)]
    [InlineData(1000, 2000, Axis.Column, 0, 500, 1000, 500)]
    public void New_window_splits_the_focused_slot_by_its_aspect_and_leaves_other_slots_alone(
        int width, int height, Axis expectedAxis, int x, int y, int w, int h)
    {
        var area = new Rect(0, 0, width, height);
        var tree = new TilingTree(default, Group.Pair(Axis.Column, new Leaf(A), new Leaf(B), area));
        var before = tree.Layout(area, NoGaps).ToDictionary(p => p.Leaf.Window!.Value, p => p.Rect);

        tree.Insert(C, A, area);
        var after = tree.Layout(area, NoGaps).ToDictionary(p => p.Leaf.Window!.Value, p => p.Rect);

        var split = Assert.IsType<Group>(tree.ParentOf(tree.LeafOf(C)!));
        Assert.Equal(expectedAxis, split.Axis);
        Assert.Equal([A, C], split.Children.Select(n => ((Leaf)n).Window!.Value));
        Assert.Equal(new Rect(x, y, w, h), after[C]);
        Assert.Equal(before[B], after[B]);
    }

    [Fact]
    public void Without_a_focused_window_the_new_one_wraps_the_whole_tree_by_the_area_aspect()
    {
        var tree = new TilingTree();
        tree.Insert(A, null, Screen);
        tree.Insert(B, A, Screen);
        var oldRoot = tree.Root;

        tree.Insert(C, new WindowId(99), Screen);

        var root = Assert.IsType<Group>(tree.Root);
        Assert.Equal(Axis.Row, root.Axis);
        Assert.Same(oldRoot, root.Children[0]);
        Assert.Equal(C, ((Leaf)root.Children[1]).Window);
        Assert.Equal([960, 960], root.Sizes);
    }

    [Fact]
    public void New_window_over_a_focused_stack_becomes_its_active_tab_without_reshaping_the_tree()
    {
        var stack = new Leaf(new Stack([A, B]));
        var other = new Leaf(new WindowId(4));
        var root = Group.Pair(Axis.Row, stack, other, Screen);
        var tree = new TilingTree(default, root);

        tree.Insert(C, B, Screen);

        Assert.Same(root, tree.Root);
        Assert.Equal([stack, other], root.Children);
        Assert.Equal([A, B, C], stack.Stack!.Windows);
        Assert.Equal(C, stack.ActiveWindow);
    }

    [Theory]
    [InlineData(Direction.Right, Axis.Row, 0)]
    [InlineData(Direction.Left, Axis.Row, 1)]
    [InlineData(Direction.Down, Axis.Column, 0)]
    [InlineData(Direction.Up, Axis.Column, 1)]
    public void Window_arriving_from_a_direction_enters_at_the_facing_side(
        Direction travelling, Axis expectedAxis, int expectedIndex)
    {
        var tree = new TilingTree();
        tree.Insert(A, null, Screen);
        tree.Insert(B, A, Screen);
        var oldRoot = tree.Root!;

        tree.Insert(C, B, Screen, travelling);

        var root = Assert.IsType<Group>(tree.Root);
        Assert.Equal(expectedAxis, root.Axis);
        Assert.Equal(C, ((Leaf)root.Children[expectedIndex]).Window);
        Assert.Same(oldRoot, root.Children[1 - expectedIndex]);
    }
}

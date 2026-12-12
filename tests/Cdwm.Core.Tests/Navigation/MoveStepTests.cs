using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Navigation;

namespace Cdwm.Core.Tests.Navigation;

public class MoveStepTests
{
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);
    private static readonly WindowId D = new(4);
    private static readonly WindowId X = new(5);
    private static readonly WindowId S1 = new(11);
    private static readonly WindowId S2 = new(12);
    private static readonly WindowId S3 = new(13);

    private static readonly Gaps NoGaps = new(0, 0);

    private static TilingTree TreeOf(Node root, Rect area)
    {
        var tree = new TilingTree(default, root);
        tree.Layout(area, NoGaps);
        return tree;
    }

    private static Dictionary<WindowId, Rect> RectsOf(TilingTree tree, Rect area) =>
        tree.Layout(area, NoGaps).ToDictionary(placed => placed.Leaf.ActiveWindow!.Value, placed => placed.Rect);

    private static WindowId[] Order(Group group) =>
        [.. group.Children.Select(child => ((Leaf)child).ActiveWindow!.Value)];

    [Fact]
    public void Two_windows_trade_places_and_keep_their_widths()
    {
        var area = new Rect(0, 0, 1800, 1000);
        var a = new Leaf(A);
        var tree = TreeOf(new Group(Axis.Row, [a, new Leaf(B)], [600, 1200]), area);

        Assert.Equal(MoveStepResult.Done, MoveStep.Apply(tree, a, Direction.Right));

        var root = Assert.IsType<Group>(tree.Root);
        Assert.Equal([B, A], Order(root));
        Assert.Equal([1200, 600], root.Sizes);
        var rects = RectsOf(tree, area);
        Assert.Equal(new Rect(1200, 0, 600, 1000), rects[A]);
        Assert.Equal(new Rect(0, 0, 1200, 1000), rects[B]);
    }

    [Fact]
    public void Moving_across_a_column_escapes_it_and_splits_its_slot_in_half()
    {
        var area = new Rect(0, 0, 1920, 1080);
        var a = new Leaf(A);
        var column = new Group(Axis.Column, [a, new Leaf(B)], [540, 540]);
        var tree = TreeOf(new Group(Axis.Row, [new Leaf(X), column], [960, 960]), area);

        Assert.Equal(MoveStepResult.Done, MoveStep.Apply(tree, a, Direction.Left));

        var root = Assert.IsType<Group>(tree.Root);
        var row = Assert.IsType<Group>(root.Children[1]);
        Assert.Equal(Axis.Row, row.Axis);
        Assert.Equal([A, B], Order(row));
        Assert.False(tree.Contains(column));
        var rects = RectsOf(tree, area);
        Assert.Equal(new Rect(0, 0, 960, 1080), rects[X]);
        Assert.Equal(new Rect(960, 0, 480, 1080), rects[A]);
        Assert.Equal(new Rect(1440, 0, 480, 1080), rects[B]);
    }

    [Fact]
    public void A_window_joins_the_stack_beside_it_as_first_tab_moving_right_and_last_tab_moving_left()
    {
        var a = new Leaf(A);
        var stack = new Leaf(new Stack([S1, S2], active: 1));
        var tree = TreeOf(new Group(Axis.Row, [a, stack], [960, 960]), new Rect(0, 0, 1920, 1080));

        Assert.Equal(MoveStepResult.ShiftFocus(A), MoveStep.Apply(tree, a, Direction.Right));
        Assert.Same(stack, tree.Root);
        Assert.Equal([A, S1, S2], stack.Stack!.Windows);
        Assert.Equal(A, stack.ActiveWindow);

        var b = new Leaf(B);
        var left = new Leaf(new Stack([S1, S2]));
        tree = TreeOf(new Group(Axis.Row, [left, b], [960, 960]), new Rect(0, 0, 1920, 1080));

        Assert.Equal(MoveStepResult.ShiftFocus(B), MoveStep.Apply(tree, b, Direction.Left));
        Assert.Same(left, tree.Root);
        Assert.Equal([S1, S2, B], left.Stack!.Windows);
        Assert.Equal(B, left.ActiveWindow);
    }

    [Fact]
    public void At_the_edge_of_its_group_the_node_climbs_and_takes_an_equal_share_where_it_lands()
    {
        var area = new Rect(0, 0, 1800, 1000);
        var a = new Leaf(A);
        var inner = new Group(Axis.Row, [new Leaf(X), a], [600, 600]);
        var tree = TreeOf(new Group(Axis.Row, [inner, new Leaf(B)], [1200, 600]), area);

        Assert.Equal(MoveStepResult.Done, MoveStep.Apply(tree, a, Direction.Right));

        var root = Assert.IsType<Group>(tree.Root);
        Assert.Equal([X, A, B], Order(root));
        Assert.Equal([800, 600, 400], root.Sizes);
        var rects = RectsOf(tree, area);
        Assert.Equal(new Rect(800, 0, 600, 1000), rects[A]);
    }

    [Fact]
    public void Moving_into_a_perpendicular_group_with_an_odd_count_splits_its_middle_child()
    {
        var a = new Leaf(A);
        var c = new Leaf(C);
        var column = new Group(Axis.Column, [new Leaf(B), c, new Leaf(D)], [360, 360, 360]);
        var tree = TreeOf(new Group(Axis.Row, [a, column], [960, 960]), new Rect(0, 0, 1920, 1080));

        Assert.Equal(MoveStepResult.Done, MoveStep.Apply(tree, a, Direction.Right));

        Assert.Same(column, tree.Root);
        Assert.Equal(3, column.Sizes.Count);
        var middle = Assert.IsType<Group>(column.Children[1]);
        Assert.Equal(Axis.Row, middle.Axis);
        Assert.Equal([A, C], Order(middle));
    }

    [Fact]
    public void In_a_row_of_three_the_first_step_pairs_the_window_with_its_neighbour()
    {
        var area = new Rect(0, 0, 1920, 1080);
        var a = new Leaf(A);
        var tree = TreeOf(new Group(Axis.Row, [a, new Leaf(B), new Leaf(C)], [640, 640, 640]), area);

        Assert.Equal(MoveStepResult.Done, MoveStep.Apply(tree, a, Direction.Right));

        var root = Assert.IsType<Group>(tree.Root);
        var pair = Assert.IsType<Group>(root.Children[0]);
        Assert.Equal([A, B], Order(pair));
        Assert.Equal([960, 960], root.Sizes);
        var rects = RectsOf(tree, area);
        Assert.Equal(new Rect(0, 0, 480, 1080), rects[A]);
        Assert.Equal(new Rect(480, 0, 480, 1080), rects[B]);
        Assert.Equal(new Rect(960, 0, 960, 1080), rects[C]);
    }

    [Fact]
    public void A_focused_tab_reorders_inside_its_stack_then_leaves_it_past_the_end()
    {
        var stack = new Leaf(new Stack([S1, S2, S3], active: 1));
        var tree = TreeOf(new Group(Axis.Row, [new Leaf(X), stack], [960, 960]), new Rect(0, 0, 1920, 1080));

        Assert.Equal(MoveStepResult.Done, MoveStep.Apply(tree, stack, Direction.Right));
        Assert.Equal([S1, S3, S2], stack.Stack!.Windows);
        Assert.Equal(S2, stack.ActiveWindow);

        Assert.Equal(MoveStepResult.ShiftFocus(S2), MoveStep.Apply(tree, stack, Direction.Right));
        Assert.Equal([S1, S3], stack.Stack.Windows);
        var root = Assert.IsType<Group>(tree.Root);
        var split = Assert.IsType<Group>(root.Children[1]);
        Assert.Equal(Axis.Row, split.Axis);
        Assert.Same(stack, split.Children[0]);
        Assert.Equal(S2, ((Leaf)split.Children[1]).Window);
    }

    [Fact]
    public void A_stack_of_one_moves_like_a_window()
    {
        var stack = new Leaf(new Stack([S1]));
        var tree = TreeOf(new Group(Axis.Row, [new Leaf(X), stack], [960, 960]), new Rect(0, 0, 1920, 1080));

        Assert.Equal(MoveStepResult.Done, MoveStep.Apply(tree, stack, Direction.Left));

        var root = Assert.IsType<Group>(tree.Root);
        Assert.Same(stack, root.Children[0]);
        Assert.Equal([S1], stack.Stack!.Windows);
    }

    [Fact]
    public void The_root_or_a_node_at_the_layout_edge_goes_further_and_an_unknown_node_does_nothing()
    {
        var lone = new Leaf(A);
        Assert.Equal(MoveStepResult.Further, MoveStep.Apply(TreeOf(lone, new Rect(0, 0, 1920, 1080)), lone, Direction.Left));

        var a = new Leaf(A);
        var tree = TreeOf(new Group(Axis.Row, [a, new Leaf(B)], [960, 960]), new Rect(0, 0, 1920, 1080));
        Assert.Equal(MoveStepResult.Further, MoveStep.Apply(tree, a, Direction.Left));
        Assert.Equal([A, B], Order((Group)tree.Root!));

        Assert.Equal(MoveStepResult.None, MoveStep.Apply(tree, new Leaf(C), Direction.Right));
    }
}

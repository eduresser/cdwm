using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;

namespace Cdwm.Core.Tests.Tiling;

public class StackingTests
{
    private static readonly Gaps NoGaps = new(0, 0);
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);
    private static readonly WindowId D = new(4);
    private static readonly WindowId E = new(5);

    [Fact]
    public void Toggle_orientation_flips_the_parent_group_and_rescales_sizes_to_the_new_axis()
    {
        var a = new Leaf(A);
        var row = new Group(Axis.Row, [a, new Leaf(B)], [600, 1200]);
        var tree = new TilingTree(default, row);
        var area = new Rect(0, 0, 1800, 900);
        tree.Layout(area, NoGaps);

        tree.ToggleOrientation(a);

        Assert.Equal(Axis.Column, row.Axis);
        Assert.Equal([300, 600], row.Sizes);
        var rects = tree.Layout(area, NoGaps).Select(placed => placed.Rect);
        Assert.Equal([new Rect(0, 0, 1800, 300), new Rect(0, 300, 1800, 600)], rects);
    }

    [Fact]
    public void Toggle_orientation_on_a_lone_root_window_changes_nothing()
    {
        var lone = new Leaf(A);
        var tree = new TilingTree(default, lone);

        tree.ToggleOrientation(lone);

        Assert.Same(lone, tree.Root);
        Assert.False(lone.IsStack);
    }

    [Fact]
    public void Toggle_orientation_on_a_selected_group_flips_that_group_itself()
    {
        var inner = new Group(Axis.Column, [new Leaf(B), new Leaf(C)], [450, 450]);
        var root = new Group(Axis.Row, [new Leaf(A), inner], [800, 1000]);
        var tree = new TilingTree(default, root);
        var area = new Rect(0, 0, 1800, 900);
        tree.Layout(area, NoGaps);

        tree.ToggleOrientation(inner);

        Assert.Equal(Axis.Row, root.Axis);
        Assert.Equal([800, 1000], root.Sizes);
        Assert.Equal(Axis.Row, inner.Axis);
        Assert.Equal([500, 500], inner.Sizes);
        var rects = tree.Layout(area, NoGaps).ToDictionary(placed => placed.Leaf.Window!.Value, placed => placed.Rect);
        Assert.Equal(new Rect(800, 0, 500, 900), rects[B]);
        Assert.Equal(new Rect(1300, 0, 500, 900), rects[C]);
    }

    [Fact]
    public void Stacking_a_window_makes_a_stack_of_one_in_the_same_node_and_slot()
    {
        var a = new Leaf(A);
        var root = new Group(Axis.Row, [a, new Leaf(B)], [700, 1300]);
        var tree = new TilingTree(default, root);
        var area = new Rect(0, 0, 2000, 1000);
        var before = tree.Layout(area, NoGaps)[0].Rect;

        var selected = tree.ToggleStacking(a, area);

        Assert.Same(a, selected);
        Assert.Same(a, root.Children[0]);
        Assert.True(a.IsStack);
        Assert.Equal([A], a.Stack!.Windows);
        Assert.Null(a.Window);
        Assert.Equal([700, 1300], root.Sizes);
        Assert.Equal(before, tree.Layout(area, NoGaps)[0].Rect);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Unstacking_spirals_the_tabs_inside_the_old_slot_and_keeps_focus_on_the_active_window(bool dissolve)
    {
        var stack = new Leaf(new Stack([A, B, C], active: 1));
        var d = new Leaf(D);
        var root = new Group(Axis.Row, [stack, d], [1600, 1600]);
        var tree = new TilingTree(default, root);
        var area = new Rect(0, 0, 3200, 900);
        tree.Layout(area, NoGaps);

        var selected = dissolve ? tree.Dissolve(stack, area) : tree.ToggleStacking(stack, area);

        Assert.Same(tree.LeafOf(B), selected);
        var outer = Assert.IsType<Group>(root.Children[0]);
        Assert.Equal([1600, 1600], root.Sizes);
        Assert.Equal(Axis.Row, outer.Axis);
        Assert.Same(stack, outer.Children[0]);
        Assert.False(stack.IsStack);
        Assert.Equal(A, stack.Window);
        var inner = Assert.IsType<Group>(outer.Children[1]);
        Assert.Equal(Axis.Column, inner.Axis);
        Assert.Equal([B, C], inner.Windows);
        Assert.Same(inner, outer.FocusPath[^1]);
        Assert.Same(tree.LeafOf(B), inner.FocusPath[^1]);

        var rects = tree.Layout(area, NoGaps).ToDictionary(placed => placed.Leaf.Window!.Value, placed => placed.Rect);
        Assert.Equal(new Rect(0, 0, 800, 900), rects[A]);
        Assert.Equal(new Rect(800, 0, 800, 450), rects[B]);
        Assert.Equal(new Rect(800, 450, 800, 450), rects[C]);
        Assert.Equal(new Rect(1600, 0, 1600, 900), rects[D]);
    }

    [Fact]
    public void Unstacking_a_single_tab_leaves_that_window_selected_in_place()
    {
        var stack = new Leaf(new Stack([A]));
        var root = new Group(Axis.Row, [stack, new Leaf(B)], [1000, 1000]);
        var tree = new TilingTree(default, root);

        var selected = tree.ToggleStacking(stack, new Rect(0, 0, 2000, 1000));

        Assert.Same(stack, selected);
        Assert.Same(stack, root.Children[0]);
        Assert.False(stack.IsStack);
        Assert.Equal(A, stack.Window);
    }

    [Fact]
    public void Stacking_with_a_group_selected_stacks_only_the_focused_window()
    {
        var b = new Leaf(B);
        var group = new Group(Axis.Column, [new Leaf(A), b], [450, 450]);
        var root = new Group(Axis.Row, [group, new Leaf(C)], [1000, 600]);
        var tree = new TilingTree(default, root);
        var area = new Rect(0, 0, 1600, 900);
        tree.Layout(area, NoGaps);

        var selected = tree.ToggleStacking(b, area);

        Assert.Same(b, selected);
        Assert.Same(group, root.Children[0]);
        Assert.Same(b, group.Children[1]);
        Assert.Equal([B], b.Stack!.Windows);
        Assert.False(tree.LeafOf(A)!.IsStack);
        Assert.Equal([A, B, C], tree.Windows);
    }

    [Fact]
    public void Dissolve_on_a_plain_window_changes_nothing()
    {
        var a = new Leaf(A);
        var root = new Group(Axis.Row, [a, new Leaf(B)], [1000, 1000]);
        var tree = new TilingTree(default, root);
        var area = new Rect(0, 0, 2000, 1000);

        Assert.Null(tree.Dissolve(a, area));

        Assert.Same(root, tree.Root);
        Assert.Same(a, root.Children[0]);
        Assert.False(a.IsStack);
        Assert.Equal(A, a.Window);
        Assert.Equal([1000, 1000], root.Sizes);
    }

    [Fact]
    public void Removing_the_active_last_tab_activates_the_new_last_and_the_final_window_removes_the_leaf()
    {
        var stack = new Leaf(new Stack([A, B, C], active: 2));
        var d = new Leaf(D);
        var tree = new TilingTree(default, new Group(Axis.Row, [stack, d], [1000, 1000]));

        tree.Remove(C);

        Assert.Equal([A, B], stack.Stack!.Windows);
        Assert.Equal(B, stack.ActiveWindow);

        tree.Remove(B);
        tree.Remove(A);

        Assert.Same(d, tree.Root);
        Assert.Equal([D], tree.Windows);
    }

    [Fact]
    public void Removing_a_tab_before_the_active_one_keeps_the_active_index()
    {
        var stack = new Leaf(new Stack([A, B, C], active: 1));
        var tree = new TilingTree(default, stack);

        tree.Remove(A);

        Assert.Equal(1, stack.Stack!.Active);
        Assert.Equal(C, stack.ActiveWindow);
    }

    [Fact]
    public void Setting_the_active_tab_ignores_out_of_range_indexes()
    {
        var stack = new Leaf(new Stack([A, B, C]));
        var tree = new TilingTree(default, stack);

        tree.SetStackActive(stack, 2);
        tree.SetStackActive(stack, 3);
        tree.SetStackActive(stack, -1);

        Assert.Equal(C, stack.ActiveWindow);
    }
}

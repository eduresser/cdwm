using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Navigation;

namespace Cdwm.Core.Tests.Navigation;

public class SelectionTests
{
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId W = new(3);
    private static readonly WindowId X = new(4);

    private static Space SpaceWith(Node root, WindowId focused)
    {
        var space = new Space(default, tilingEnabled: true, (_, _) => new Size(400, 300));
        space.Tree.Root = root;
        space.Focus.Touch(focused);
        return space;
    }

    // H = row[ A, G = column[ B, W ] ]; W is focused but G's first child is B.
    private static (Space Space, Group H, Group G, Leaf W) Nested()
    {
        var w = new Leaf(W);
        var g = new Group(Axis.Column, [new Leaf(B), w], [500, 500]);
        var h = new Group(Axis.Row, [new Leaf(A), g], [960, 960]);
        return (SpaceWith(h, W), h, g, w);
    }

    [Fact]
    public void Focus_out_twice_then_in_twice_walks_back_down_to_the_focused_window()
    {
        var (space, h, g, w) = Nested();

        Assert.Same(g, Selection.FocusOut(space));
        Assert.Same(h, Selection.FocusOut(space));
        Assert.Same(h, space.Selection);

        Assert.Null(Selection.FocusOut(space));
        Assert.Same(h, space.Selection);

        Assert.Same(g, Selection.FocusIn(space));
        Assert.Same(g, space.Selection);
        Assert.Same(w, Selection.FocusIn(space));
        Assert.Null(space.Selection);

        Assert.Null(Selection.FocusIn(space));
        Assert.Null(space.Selection);
    }

    [Fact]
    public void Focus_out_pushes_the_node_on_top_of_the_parent_focus_path_once()
    {
        var (space, h, g, w) = Nested();
        g.FocusPath.AddRange([w, g.Children[0]]);

        Selection.FocusOut(space);
        Selection.FocusOut(space);

        Assert.Equal<Node>([g.Children[0], w], g.FocusPath);
        Assert.Equal<Node>([g], h.FocusPath);
    }

    [Fact]
    public void Focus_in_falls_back_to_the_first_child_when_the_remembered_one_left_the_group()
    {
        var (space, _, g, _) = Nested();
        g.FocusPath.Add(new Leaf(X));
        space.Selection = g;

        Assert.Same(g.Children[0], Selection.FocusIn(space));
        Assert.Null(space.Selection);
    }

    [Fact]
    public void A_selection_no_longer_in_the_tree_is_dropped_and_focus_out_starts_from_the_window()
    {
        var (space, _, g, _) = Nested();
        space.Selection = new Group(Axis.Row, [new Leaf(X)], [100]);

        Assert.Null(Selection.FocusIn(space));
        Assert.Null(space.Selection);
        Assert.Same(g, Selection.FocusOut(space));
    }

    [Fact]
    public void A_focused_floating_window_has_nothing_to_select()
    {
        var (space, _, _, _) = Nested();
        space.Focus.Touch(X);

        Assert.Null(Selection.FocusOut(space));
        Assert.Null(space.Selection);
    }
}

using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Navigation;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tests.Navigation;

public class MouseResizeTests
{
    private static readonly Gaps NoGaps = new(Inner: 0, Outer: 0);
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);

    private static Space SpaceWith(Node root, Rect area)
    {
        var space = new Space(default, tilingEnabled: true, (_, _) => new Size(400, 300));
        space.Tree.Root = root;
        space.Tree.Layout(area, NoGaps);
        return space;
    }

    private static MouseResizeSession Begin(Space space, WindowId window) =>
        MouseResizeSession.Begin(space, window, space.Tree.LeafOf(window)!.LastRect, NoGaps, 0)!;

    [Fact]
    public void Dragging_the_right_border_moves_the_seam_and_reports_only_the_neighbour()
    {
        var area = new Rect(0, 0, 1920, 1000);
        var row = new Group(Axis.Row, [new Leaf(A), new Leaf(B)], [960, 960]);
        var space = SpaceWith(row, area);
        var store = new ConstraintStore();
        var session = Begin(space, A);

        var changed = session.Update(new Rect(0, 0, 1060, 1000), store, area);

        Assert.Equal([B], changed);
        Assert.Equal([1060, 860], row.Sizes);
        Assert.Equal(new Rect(1060, 0, 860, 1000), space.Tree.LeafOf(B)!.LastRect);

        // Later frames are measured from the drag start, not from the previous frame.
        Assert.Equal([B], session.Update(new Rect(0, 0, 1000, 1000), store, area));
        Assert.Equal([1000, 920], row.Sizes);
    }

    [Fact]
    public void A_one_pixel_jitter_moves_no_seam()
    {
        var area = new Rect(0, 0, 1920, 1000);
        var row = new Group(Axis.Row, [new Leaf(A), new Leaf(B)], [960, 960]);
        var space = SpaceWith(row, area);
        var session = Begin(space, A);

        var changed = session.Update(new Rect(-1, 0, 962, 1000), new ConstraintStore(), area);

        Assert.Empty(changed);
        Assert.Equal([960, 960], row.Sizes);
    }

    [Fact]
    public void Each_border_moves_the_seam_it_touches_even_higher_up_in_the_layout()
    {
        var area = new Rect(0, 0, 1920, 1000);
        var column = new Group(Axis.Column, [new Leaf(B), new Leaf(C)], [500, 500]);
        var row = new Group(Axis.Row, [new Leaf(A), column], [960, 960]);
        var space = SpaceWith(row, area);
        var store = new ConstraintStore();

        var down = Begin(space, B);
        Assert.Equal([C], down.Update(new Rect(960, 0, 960, 550), store, area));
        down.Finish();
        Assert.Equal([550, 450], column.Sizes);
        Assert.Equal([960, 960], row.Sizes);

        var left = Begin(space, B);
        var changed = left.Update(new Rect(880, 0, 1040, 550), store, area);
        left.Finish();

        Assert.Equal([A, C], changed);
        Assert.Equal(880, space.Tree.LeafOf(A)!.LastRect.Width);
        Assert.Equal(new Rect(880, 0, 1040, 550), space.Tree.LeafOf(B)!.LastRect);
        Assert.Equal(new Rect(880, 550, 1040, 450), space.Tree.LeafOf(C)!.LastRect);
    }

    [Fact]
    public void A_screen_edge_moves_nothing_and_the_seam_stops_at_the_neighbours_minimum()
    {
        var area = new Rect(0, 0, 1400, 1000);
        var row = new Group(Axis.Row, [new Leaf(A), new Leaf(B)], [1000, 400]);
        var space = SpaceWith(row, area);
        var store = new ConstraintStore();
        store.SetDeclared(B, new Size(380, 200), default);

        var edge = Begin(space, A);
        Assert.Empty(edge.Update(new Rect(-50, 0, 1050, 1000), store, area));
        Assert.Equal([1000, 400], row.Sizes);
        edge.Finish();

        var right = Begin(space, A);
        Assert.Equal([B], right.Update(new Rect(0, 0, 1060, 1000), store, area));
        Assert.Equal([1020, 380], row.Sizes);
    }

    [Fact]
    public void The_seam_stops_at_the_pane_limit_when_the_neighbour_declares_less()
    {
        var area = new Rect(0, 0, 1400, 1000);
        var row = new Group(Axis.Row, [new Leaf(A), new Leaf(B)], [1000, 400]);
        var space = SpaceWith(row, area);
        var session = Begin(space, A);

        session.Update(new Rect(0, 0, 1060, 1000), new ConstraintStore(), area);

        Assert.Equal([1040, 360], row.Sizes);
    }
}

using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Navigation;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tests.Navigation;

public class ResizeTests
{
    private static readonly Gaps NoGaps = new(Inner: 0, Outer: 0);

    private static Leaf Window(long id) => new(new WindowId(id));

    private static Rect Area(int width, int height = 1000) => new(0, 0, width, height);

    private static (TilingTree Tree, Group Row) Row(params (Leaf Leaf, int Size)[] children)
    {
        var row = new Group(Axis.Row, children.Select(c => (Node)c.Leaf), children.Select(c => c.Size));
        return (new TilingTree(default, row), row);
    }

    private static void Learn(ConstraintStore store, long id, int width)
    {
        var area = Area(4000);
        var asked = new Rect(0, 0, width - 100, 500);
        var seen = new Rect(0, 0, width, 500);
        store.Observe(new WindowId(id), asked, seen, area, TimeSpan.Zero);
        store.Observe(new WindowId(id), asked, seen, area, TimeSpan.FromMilliseconds(1500));
        Assert.Equal(width, store.Of(new WindowId(id)).LearnedMin.Width);
    }

    [Fact]
    public void Widening_takes_from_the_leading_neighbour_when_the_trailing_one_sits_on_its_minimum()
    {
        var a = Window(1);
        var b = Window(2);
        var c = Window(3);
        var (tree, row) = Row((a, 600), (b, 600), (c, 600));
        var store = new ConstraintStore();
        store.SetDeclared(new WindowId(3), new Size(600, 200), default);
        var area = Area(1800);
        Clamp.Run(tree, area, NoGaps, store, 0);

        Assert.True(Resizer.Step(tree, b, Direction.Right, 12, area, NoGaps, 0, store));

        Assert.Equal([588, 612, 600], row.Sizes);
        Assert.Equal(new Rect(588, 0, 612, 1000), b.LastRect);
    }

    [Fact]
    public void Widening_moves_the_trailing_seam_first()
    {
        var a = Window(1);
        var b = Window(2);
        var c = Window(3);
        var (tree, row) = Row((a, 600), (b, 600), (c, 600));
        var store = new ConstraintStore();
        var area = Area(1800);
        Clamp.Run(tree, area, NoGaps, store, 0);

        Assert.True(Resizer.Step(tree, b, Direction.Right, 12, area, NoGaps, 0, store));

        Assert.Equal([600, 612, 588], row.Sizes);
    }

    [Fact]
    public void Shortening_climbs_to_the_column_ancestor_and_moves_its_bottom_seam()
    {
        var a = Window(1);
        var b = Window(2);
        var c = Window(3);
        var top = new Group(Axis.Row, [a, b], [500, 500]);
        var column = new Group(Axis.Column, [top, c], [600, 400]);
        var tree = new TilingTree(default, column);
        var store = new ConstraintStore();
        var area = Area(1000);
        Clamp.Run(tree, area, NoGaps, store, 0);

        Assert.True(Resizer.Step(tree, b, Direction.Up, 14, area, NoGaps, 0, store));

        Assert.Equal([586, 414], column.Sizes);
        Assert.Equal([500, 500], top.Sizes);
    }

    [Fact]
    public void Step_amount_accelerates_to_twenty_and_restarts_on_a_new_direction_or_reset()
    {
        var session = new ResizeSession();

        var right = Enumerable.Range(0, 6).Select(_ => session.NextAmount(Direction.Right)).ToArray();
        var down = session.NextAmount(Direction.Down);
        session.NextAmount(Direction.Down);
        session.Reset();

        Assert.Equal([12, 14, 16, 18, 20, 20], right);
        Assert.Equal(12, down);
        Assert.Equal(12, session.NextAmount(Direction.Down));
    }

    [Fact]
    public void Narrowing_stops_at_the_pane_limit()
    {
        var narrow = Window(1);
        var wide = Window(2);
        var (tree, row) = Row((narrow, 400), (wide, 1500));
        var store = new ConstraintStore();
        var area = Area(1900);
        Clamp.Run(tree, area, NoGaps, store, 0);

        Assert.True(Resizer.Step(tree, narrow, Direction.Left, 20, area, NoGaps, 0, store));
        Assert.Equal(380, narrow.LastRect.Width);
        Assert.True(Resizer.Step(tree, narrow, Direction.Left, 20, area, NoGaps, 0, store));
        Assert.Equal(360, narrow.LastRect.Width);

        Assert.False(Resizer.Step(tree, narrow, Direction.Left, 20, area, NoGaps, 0, store));
        Assert.Equal([360, 1540], row.Sizes);
    }

    [Fact]
    public void A_pair_narrower_than_two_panes_never_resizes()
    {
        var a = Window(1);
        var b = Window(2);
        var (tree, row) = Row((a, 350), (b, 350));
        var store = new ConstraintStore();
        var area = Area(700);
        Clamp.Run(tree, area, NoGaps, store, 0);

        Assert.False(Resizer.Step(tree, a, Direction.Right, 12, area, NoGaps, 0, store));
        Assert.False(Resizer.Step(tree, a, Direction.Left, 12, area, NoGaps, 0, store));

        Assert.Equal([350, 350], row.Sizes);
    }

    [Fact]
    public void Narrowing_against_a_learned_minimum_forgets_it_and_retries_once()
    {
        var a = Window(1);
        var b = Window(2);
        var (tree, row) = Row((a, 800), (b, 800));
        var store = new ConstraintStore();
        Learn(store, 2, 800);
        var area = Area(1600);
        Clamp.Run(tree, area, NoGaps, store, 0);

        Assert.True(Resizer.Step(tree, b, Direction.Left, 20, area, NoGaps, 0, store));

        Assert.Equal(0, store.Of(new WindowId(2)).LearnedMin.Width);
        Assert.Equal([820, 780], row.Sizes);
    }

    [Fact]
    public void Widening_never_forgets_a_learned_minimum()
    {
        var a = Window(1);
        var b = Window(2);
        var (tree, row) = Row((a, 800), (b, 800));
        var store = new ConstraintStore();
        Learn(store, 1, 800);
        var area = Area(1600);
        Clamp.Run(tree, area, NoGaps, store, 0);

        Assert.False(Resizer.Step(tree, b, Direction.Right, 20, area, NoGaps, 0, store));

        Assert.Equal(800, store.Of(new WindowId(1)).LearnedMin.Width);
        Assert.Equal([800, 800], row.Sizes);
    }
}

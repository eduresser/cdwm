using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tests.Sizing;

public class ClampTests
{
    private static readonly Gaps NoGaps = new(Inner: 0, Outer: 0);

    private sealed class Constraints : IConstraintSource
    {
        private readonly Dictionary<WindowId, SizeConstraints> _byWindow = [];

        public Constraints Declare(long id, int width, int height)
        {
            _byWindow[new WindowId(id)] = _byWindow.GetValueOrDefault(new WindowId(id)) with { DeclaredMin = new Size(width, height) };
            return this;
        }

        public Constraints Learn(long id, int width, int height)
        {
            _byWindow[new WindowId(id)] = _byWindow.GetValueOrDefault(new WindowId(id)) with { LearnedMin = new Size(width, height) };
            return this;
        }

        public SizeConstraints Of(WindowId w) => _byWindow.GetValueOrDefault(w);
    }

    private static Leaf Window(long id) => new(new WindowId(id));

    private static TilingTree Tree(Node root) => new(default, root);

    [Fact]
    public void A_leaf_minimum_caps_the_declared_size_beats_the_learned_one_and_adds_its_own_gap_insets()
    {
        var gaps = new Gaps(Inner: 8, Outer: 0);
        var left = Window(1);
        var right = Window(2);
        var tree = Tree(new Group(Axis.Row, [left, right], [960, 960]));
        var c = new Constraints().Declare(1, 1600, 300).Learn(1, 500, 0);

        Assert.Equal(1400 + 8 + 4, Clamp.MinAlong(tree, left, Axis.Row, gaps, c, tabBarHeight: 0));
        Assert.Equal(300 + 8 + 8, Clamp.MinAlong(tree, left, Axis.Column, gaps, c, tabBarHeight: 0));
        Assert.Equal(200 + 4 + 8, Clamp.MinAlong(tree, right, Axis.Row, gaps, c, tabBarHeight: 0));
        Assert.Equal(120 + 8 + 8, Clamp.MinAlong(tree, right, Axis.Column, gaps, c, tabBarHeight: 0));
    }

    [Fact]
    public void A_window_declaring_less_than_the_floor_still_gets_the_floor_when_the_layout_cannot_fit()
    {
        var first = Window(1);
        var tree = Tree(new Group(Axis.Column, [first, Window(2), Window(3)], [100, 100, 100]));
        var c = new Constraints().Declare(1, 50, 40).Declare(2, 50, 40).Declare(3, 50, 40);

        var result = Clamp.Run(tree, new Rect(0, 0, 300, 300), NoGaps, c, tabBarHeight: 0);

        Assert.True(result.Infeasible);
        Assert.Equal(120, Clamp.MinAlong(tree, first, Axis.Column, NoGaps, c, tabBarHeight: 0));
    }

    [Fact]
    public void A_group_that_fits_moves_room_from_the_roomiest_child_to_the_neediest()
    {
        var group = new Group(Axis.Row, [Window(1), Window(2)], [300, 900]);
        var tree = Tree(group);
        var c = new Constraints().Declare(1, 500, 0).Declare(2, 200, 0);

        var result = Clamp.Run(tree, new Rect(0, 0, 1200, 800), NoGaps, c, tabBarHeight: 0);

        Assert.Equal([500, 700], group.Sizes);
        Assert.Equal(new ClampResult(Changed: true, Infeasible: false), result);
        Assert.Equal(new Rect(0, 0, 500, 800), tree.Layout(new Rect(0, 0, 1200, 800), NoGaps)[0].Rect);
    }

    [Fact]
    public void A_group_that_cannot_fit_shares_its_length_in_proportion_to_the_needs_and_is_infeasible()
    {
        var group = new Group(Axis.Row, [Window(1), Window(2)], [500, 500]);
        var tree = Tree(group);
        // 600 + 600 does not fit down either, so the group stays side by side.
        var c = new Constraints().Declare(1, 800, 600).Declare(2, 400, 600);
        var area = new Rect(0, 0, 1000, 1000);

        var result = Clamp.Run(tree, area, NoGaps, c, tabBarHeight: 0);

        Assert.Equal(Axis.Row, group.Axis);
        Assert.Equal([667, 333], group.Sizes);
        Assert.True(result.Infeasible);
    }

    [Fact]
    public void A_group_turns_only_when_the_layout_cannot_fit_and_the_other_way_does_then_settles()
    {
        var group = new Group(Axis.Row, [Window(1), Window(2)], [500, 500]);
        var tree = Tree(group);
        var c = new Constraints().Declare(1, 600, 300).Declare(2, 600, 300);
        var area = new Rect(0, 0, 1000, 1000);

        var first = Clamp.Run(tree, area, NoGaps, c, tabBarHeight: 0);
        var second = Clamp.Run(tree, area, NoGaps, c, tabBarHeight: 0);

        Assert.Equal(Axis.Column, group.Axis);
        Assert.Equal([500, 500], group.Sizes);
        Assert.Equal(new ClampResult(Changed: true, Infeasible: false), first);
        Assert.Equal(new ClampResult(Changed: false, Infeasible: false), second);
        Assert.True(Clamp.Fits(tree, area, NoGaps, c, tabBarHeight: 0));
    }

    [Fact]
    public void A_group_that_fits_is_resized_rather_than_turned()
    {
        var group = new Group(Axis.Row, [Window(1), Window(2)], [500, 500]);
        var tree = Tree(group);
        var c = new Constraints().Declare(1, 700, 300);
        var area = new Rect(0, 0, 1000, 1000);

        Assert.True(Clamp.Fits(tree, area, NoGaps, c, tabBarHeight: 0));
        Clamp.Run(tree, area, NoGaps, c, tabBarHeight: 0);

        Assert.Equal(Axis.Row, group.Axis);
        Assert.Equal([700, 300], group.Sizes);
    }

    [Fact]
    public void An_inner_group_that_overflows_down_turns_across_and_then_takes_room_by_need()
    {
        // The right-hand column needs 600 + 300 in an 800 tall area but fits across its 1200 px.
        var inner = new Group(Axis.Column, [Window(2), Window(3)], [400, 400]);
        var root = new Group(Axis.Row, [Window(1), inner], [400, 1200]);
        var tree = Tree(root);
        var c = new Constraints().Declare(1, 300, 200).Declare(2, 400, 600).Declare(3, 700, 300);
        var area = new Rect(0, 0, 1600, 800);

        var result = Clamp.Run(tree, area, NoGaps, c, tabBarHeight: 0);

        Assert.Equal(Axis.Row, inner.Axis);
        Assert.Equal([500, 700], inner.Sizes);
        Assert.Equal([400, 1200], root.Sizes);
        Assert.False(result.Infeasible);
        Assert.False(Clamp.Run(tree, area, NoGaps, c, tabBarHeight: 0).Changed);
    }

    [Fact]
    public void A_stack_needs_its_largest_member_on_each_axis_plus_the_tab_bar_and_gap_insets()
    {
        var gaps = new Gaps(Inner: 8, Outer: 0);
        var stack = new Leaf(new Stack([new WindowId(1), new WindowId(2)]));
        var tree = Tree(stack);
        var c = new Constraints().Declare(1, 400, 300).Declare(2, 700, 200);

        Assert.Equal(700 + 16, Clamp.MinAlong(tree, stack, Axis.Row, gaps, c, tabBarHeight: 28));
        Assert.Equal(328 + 16, Clamp.MinAlong(tree, stack, Axis.Column, gaps, c, tabBarHeight: 28));
        Assert.Equal(300 + 16, Clamp.MinAlong(tree, new Leaf(new WindowId(1)), Axis.Column, gaps, c, tabBarHeight: 28));
    }
}

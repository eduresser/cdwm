using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;

namespace Cdwm.Core.Tests.Tiling;

public class LayoutTests
{
    private static readonly Rect Screen = new(0, 0, 1920, 1080);

    [Fact]
    public void Single_window_fills_the_work_area_minus_the_inner_gap_on_every_side()
    {
        var leaf = new Leaf(new WindowId(1));

        var placed = TreeLayout.Compute(leaf, Screen, new Gaps(8, 0));

        Assert.Equal([(leaf, new Rect(8, 8, 1904, 1064))], placed);
        Assert.Equal(new Rect(8, 8, 1904, 1064), leaf.LastRect);
    }

    [Fact]
    public void Side_by_side_windows_are_inner_apart_and_inner_plus_outer_from_the_edges()
    {
        var left = new Leaf(new WindowId(1));
        var right = new Leaf(new WindowId(2));
        var root = Group.Pair(Axis.Row, left, right, Screen);

        var placed = TreeLayout.Compute(root, Screen, new Gaps(8, 10));

        Assert.Equal(new Rect(18, 18, 938, 1044), placed[0].Rect);
        Assert.Equal(new Rect(964, 18, 938, 1044), placed[1].Rect);
        Assert.Equal(8, placed[1].Rect.X - placed[0].Rect.Right);
        Assert.Equal(18, Screen.Right - placed[1].Rect.Right);
        Assert.Equal(18, Screen.Bottom - placed[0].Rect.Bottom);
    }

    [Fact]
    public void Neighbours_found_higher_up_the_tree_get_half_gaps_and_odd_gaps_stay_exact()
    {
        var a = new Leaf(new WindowId(1));
        var b = new Leaf(new WindowId(2));
        var c = new Leaf(new WindowId(3));
        var right = new Group(Axis.Column, [b, c], [540, 540]);
        var root = new Group(Axis.Row, [a, right], [960, 960]);

        var placed = TreeLayout.Compute(root, Screen, new Gaps(3, 0)).ToDictionary(p => p.Leaf, p => p.Rect);

        Assert.Equal(new Rect(3, 3, 955, 1074), placed[a]);
        Assert.Equal(new Rect(961, 3, 956, 535), placed[b]);
        Assert.Equal(new Rect(961, 541, 956, 536), placed[c]);
        Assert.Equal(3, placed[b].X - placed[a].Right);
        Assert.Equal(3, placed[c].Y - placed[b].Bottom);
        Assert.Equal(new Rect(960, 0, 960, 1080), right.LastRect);
    }

    [Fact]
    public void Sizes_rescale_proportionally_with_the_residue_on_the_last_child()
    {
        var first = new Leaf(new WindowId(1));
        var second = new Leaf(new WindowId(2));
        var root = new Group(Axis.Row, [first, second], [640, 1280]);

        var placed = TreeLayout.Compute(root, new Rect(0, 0, 2560, 1440), new Gaps(0, 0));

        Assert.Equal([853, 1707], root.Sizes);
        Assert.Equal(new Rect(0, 0, 853, 1440), placed[0].Rect);
        Assert.Equal(new Rect(853, 0, 1707, 1440), placed[1].Rect);
    }
}

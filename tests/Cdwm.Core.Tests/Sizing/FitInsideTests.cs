using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tests.Sizing;

public class FitInsideTests
{
    private static readonly Rect Work = new(0, 0, 1920, 1080);
    private static readonly Gaps Gaps = new(Inner: 8, Outer: 0);

    [Fact]
    public void An_oversized_window_is_shifted_left_inside_the_bounds_overlapping_its_neighbour()
    {
        var bounds = FitInside.Bounds(Work, Gaps, top: 0);
        var slot = new Rect(1500, 8, 300, 500);

        var request = FitInside.Request(slot, new Size(600, 120), bounds);

        Assert.Equal(new Rect(8, 8, 1904, 1064), bounds);
        Assert.Equal(new Rect(1312, 8, 600, 500), request);
        Assert.Equal(1912, request.Right);
    }

    [Fact]
    public void A_minimum_larger_than_the_area_takes_the_bounds_aligned_top_left_and_stacks_skip_the_bar()
    {
        var huge = new Size(5000, 5000);

        Assert.Equal(new Rect(8, 8, 1904, 1064),
            FitInside.Request(new Rect(960, 540, 952, 532), huge, FitInside.Bounds(Work, Gaps, top: 0)));
        Assert.Equal(new Rect(8, 36, 1904, 1036),
            FitInside.Request(new Rect(960, 568, 952, 504), huge, FitInside.Bounds(Work, Gaps, top: 28)));
    }

    [Fact]
    public void A_window_that_meets_its_minimum_keeps_its_slot()
    {
        var slot = new Rect(1500, 8, 412, 500);

        Assert.Equal(slot, FitInside.Request(slot, new Size(400, 500), FitInside.Bounds(Work, Gaps, top: 0)));
    }

    [Fact]
    public void An_overflow_is_pulled_inside_keeping_its_size_and_is_not_moved_again_once_there()
    {
        var bounds = FitInside.Bounds(Work, Gaps, top: 0);
        var observed = new Rect(1500, 600, 700, 600);

        var pulled = FitInside.PullInside(observed, bounds);

        Assert.Equal(new Rect(1212, 472, 700, 600), pulled);
        Assert.Null(FitInside.PullInside(pulled!.Value, bounds));
        Assert.Null(FitInside.PullInside(pulled.Value with { X = 1213 }, bounds));
    }

    [Fact]
    public void First_float_of_a_window_wanting_more_than_its_maximum_gets_two_thirds_of_the_area()
    {
        var wanted = new Size(1900, 1000);

        Assert.Equal(new Size(1280, 720),
            FloatingSize.First(wanted, new SizeConstraints(default, new Size(1800, 900), default), Work));
        Assert.Equal(new Size(1500, 800),
            FloatingSize.First(wanted, new SizeConstraints(new Size(1500, 800), new Size(1800, 900), default), Work));
        Assert.Equal(new Size(500, 400),
            FloatingSize.First(wanted, new SizeConstraints(default, new Size(500, 400), default), Work));
    }

    [Fact]
    public void First_float_keeps_a_fitting_size_and_gives_an_unusable_one_at_least_the_fallback()
    {
        Assert.Equal(new Size(800, 600), FloatingSize.First(new Size(800, 600), SizeConstraints.None, Work));
        Assert.Equal(new Size(320, 240), FloatingSize.First(new Size(0, 0), SizeConstraints.None, Work));
        Assert.Equal(new Size(1920, 1080),
            FloatingSize.First(new Size(9000, 9000), new SizeConstraints(new Size(8000, 8000), new Size(9999, 9999), default), Work));
    }
}

using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tests.Sizing;

public class MinimumLearnerTests
{
    private static readonly WindowId Win = new(1);
    private static readonly Rect Area = new(0, 0, 1920, 1080);

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static Rect Asked(int width) => new(100, 100, width, 500);

    private static Rect Seen(int width) => new(100, 100, width, 500);

    [Fact]
    public void Only_an_overflow_past_the_slack_that_lasts_the_hold_time_is_learned()
    {
        var store = new ConstraintStore();

        Assert.False(store.Observe(Win, Asked(600), Seen(630), Area, Ms(0)));
        Assert.False(store.Observe(Win, Asked(600), Seen(630), Area, Ms(2000)));
        Assert.Equal(0, store.Of(Win).LearnedMin.Width);

        Assert.False(store.Observe(Win, Asked(600), Seen(700), Area, Ms(3000)));
        Assert.False(store.Observe(Win, Asked(600), Seen(700), Area, Ms(4000)));
        Assert.Equal(0, store.Of(Win).LearnedMin.Width);

        Assert.False(store.Observe(Win, Asked(600), Seen(702), Area, Ms(4400)));
        Assert.True(store.Observe(Win, Asked(600), Seen(700), Area, Ms(4500)));
        Assert.Equal(new Size(700, 0), store.Of(Win).LearnedMin);
    }

    [Fact]
    public void A_size_change_beyond_the_jitter_restarts_the_hold_time()
    {
        var store = new ConstraintStore();

        store.Observe(Win, Asked(600), Seen(700), Area, Ms(0));
        store.Observe(Win, Asked(600), Seen(710), Area, Ms(1000));
        Assert.False(store.Observe(Win, Asked(600), Seen(710), Area, Ms(2000)));
        Assert.True(store.Observe(Win, Asked(600), Seen(710), Area, Ms(2500)));
        Assert.Equal(710, store.Of(Win).LearnedMin.Width);
    }

    [Fact]
    public void Learned_width_is_capped_at_three_quarters_of_the_area_and_reports_no_change_once_capped()
    {
        var store = new ConstraintStore();

        store.Observe(Win, Asked(600), Seen(1800), Area, Ms(0));
        Assert.True(store.Observe(Win, Asked(600), Seen(1800), Area, Ms(1500)));
        Assert.Equal(1440, store.Of(Win).LearnedMin.Width);

        Assert.False(store.Observe(Win, Asked(600), Seen(1800), Area, Ms(3000)));
        Assert.Equal(1440, store.Of(Win).LearnedMin.Width);
    }

    [Fact]
    public void A_declared_minimum_larger_than_the_learned_one_replaces_it_when_learning()
    {
        var store = new ConstraintStore();
        store.SetDeclared(Win, new Size(900, 400), default);

        store.Observe(Win, Asked(600), Seen(700), Area, Ms(0));
        Assert.True(store.Observe(Win, Asked(600), Seen(700), Area, Ms(1500)));

        Assert.Equal(new Size(900, 400), store.Of(Win).LearnedMin);
    }

    [Fact]
    public void Fitting_a_smaller_request_lowers_the_learned_minimum()
    {
        var store = Learned700();

        Assert.False(store.Observe(Win, Asked(700), Seen(699), Area, Ms(5000)));
        Assert.Equal(700, store.Of(Win).LearnedMin.Width);

        Assert.True(store.Observe(Win, Asked(650), Seen(650), Area, Ms(6000)));
        Assert.Equal(650, store.Of(Win).LearnedMin.Width);
    }

    [Fact]
    public void Closing_or_a_dpi_change_forgets_the_learned_minimum()
    {
        var closed = Learned700();
        closed.Remove(Win);
        Assert.Equal(SizeConstraints.None, closed.Of(Win));

        var rescaled = Learned700();
        rescaled.SetDeclared(Win, new Size(300, 200), default);
        rescaled.InvalidateDpi(Win);
        Assert.Equal(new SizeConstraints(new Size(300, 200), default, default), rescaled.Of(Win));
    }

    [Fact]
    public void Forget_clears_one_axis_and_reports_whether_anything_was_learned()
    {
        var store = Learned700();

        Assert.False(store.Forget(Win, Axis.Column));
        Assert.True(store.Forget(Win, Axis.Row));
        Assert.Equal(default, store.Of(Win).LearnedMin);
    }

    [Fact]
    public void Effective_minimum_applies_the_floor_and_caps_the_declared_minimum()
    {
        var c = new SizeConstraints(new Size(1600, 300), default, new Size(500, 0));

        Assert.Equal(new Size(1400, 300), c.EffectiveMin);
        Assert.Equal(new Size(200, 120), SizeConstraints.None.EffectiveMin);
        Assert.True(new SizeConstraints(new Size(400, 300), new Size(400, 300), default).IsFixedSize);
        Assert.False(SizeConstraints.None.IsFixedSize);
    }

    private static ConstraintStore Learned700()
    {
        var store = new ConstraintStore();
        store.Observe(Win, Asked(600), Seen(700), Area, Ms(0));
        store.Observe(Win, Asked(600), Seen(700), Area, Ms(1500));
        Assert.Equal(700, store.Of(Win).LearnedMin.Width);
        return store;
    }
}

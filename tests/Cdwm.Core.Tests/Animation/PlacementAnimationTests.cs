using Cdwm.Core.Animation;
using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tests.Animation;

public sealed class PlacementAnimationTests
{
    private static readonly Rect Start = new(0, 0, 400, 300);
    private static readonly Rect Target = new(400, 0, 800, 600);
    private const long T0 = 1_000;
    private const int Duration = 350;

    private static PlacementAnimation Slide() => new(Start, Target, T0, Duration);

    [Fact]
    public void Shows_the_start_rect_at_and_before_the_start()
    {
        var slide = Slide();

        Assert.Equal(Start, slide.At(T0));
        Assert.Equal(Start, slide.At(T0 - 50));
        Assert.False(slide.IsDone(T0));
    }

    [Theory]
    [InlineData(Duration)]
    [InlineData(Duration + 1)]
    [InlineData(Duration + 10_000)]
    public void Lands_exactly_on_the_target_once_the_duration_has_elapsed(int elapsed)
    {
        var slide = Slide();

        Assert.Equal(Target, slide.At(T0 + elapsed));
        Assert.True(slide.IsDone(T0 + elapsed));
    }

    [Fact]
    public void Halfway_in_time_follows_the_out_quint_curve()
    {
        // t = 0.5 eases to 1 - 0.5^5 = 0.96875.
        var shown = Slide().At(T0 + 175);

        Assert.Equal(Rect.FromEdges(388, 0, 1175, 591), shown);
        Assert.False(Slide().IsDone(T0 + 175));
    }

    [Fact]
    public void Every_edge_moves_monotonically_toward_the_target_without_overshoot()
    {
        var slide = Slide();
        var previous = slide.At(T0);

        for (var ms = 1; ms <= Duration; ms++)
        {
            var shown = slide.At(T0 + ms);
            Assert.InRange(shown.X, previous.X, Target.X);
            Assert.InRange(shown.Right, previous.Right, Target.Right);
            Assert.InRange(shown.Bottom, previous.Bottom, Target.Bottom);
            Assert.Equal(0, shown.Y);
            previous = shown;
        }
    }

    [Fact]
    public void Retarget_mid_slide_continues_from_the_shown_rect_with_a_fresh_duration()
    {
        var slide = Slide();
        var shown = slide.At(T0 + 100);
        var newTarget = new Rect(0, 600, 400, 300);

        var next = slide.Retarget(newTarget, T0 + 100, Duration);

        Assert.Equal(shown, next.From);
        Assert.Equal(shown, next.At(T0 + 100));
        Assert.NotEqual(Start, next.At(T0 + 100));
        Assert.Equal(newTarget, next.To);
        Assert.False(next.IsDone(T0 + 100 + Duration - 1));
        Assert.Equal(newTarget, next.At(T0 + 100 + Duration));
    }

    [Fact]
    public void Zero_duration_is_done_at_once_on_the_target()
    {
        var slide = new PlacementAnimation(Start, Target, T0, 0);

        Assert.True(slide.IsDone(T0));
        Assert.Equal(Target, slide.At(T0));
    }

    [Fact]
    public void Negative_duration_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlacementAnimation(Start, Target, T0, -1));
    }
}

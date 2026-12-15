using Cdwm.Core.Input;

namespace Cdwm.Core.Tests.Input;

public class SwipeDetectorTests
{
    private readonly SwipeDetector _detector = new(1000, 600);

    private SwipeSignal Three(int x, int y = 300) =>
        _detector.Feed([new TouchContact(x, y), new TouchContact(x + 50, y), new TouchContact(x + 100, y)]);

    [Fact]
    public void The_third_finger_is_announced_before_any_movement()
    {
        Assert.Equal(SwipeSignal.ThreeFingersDown, Three(600));
        Assert.Equal(SwipeSignal.None, Three(590));
    }

    [Fact]
    public void A_left_swipe_fires_once_when_the_travel_is_enough()
    {
        Three(600);
        Assert.Equal(SwipeSignal.None, Three(550));
        Assert.Equal(SwipeSignal.FingersLeft, Three(400));
        Assert.Equal(SwipeSignal.None, Three(200));
    }

    [Fact]
    public void A_right_swipe_is_reported()
    {
        Three(100);
        Assert.Equal(SwipeSignal.FingersRight, Three(300));
    }

    [Fact]
    public void Short_movement_does_not_fire_and_a_vertical_one_is_reported_once()
    {
        Three(500);
        Assert.Equal(SwipeSignal.None, Three(450));
        Assert.Equal(SwipeSignal.FingersVertical, Three(450, 100));
        Assert.Equal(SwipeSignal.None, Three(450, 20));
    }

    [Fact]
    public void Lifting_all_fingers_allows_the_next_swipe()
    {
        Three(600);
        Assert.Equal(SwipeSignal.FingersLeft, Three(300));
        _detector.Feed([]);
        Assert.Equal(SwipeSignal.ThreeFingersDown, Three(600));
        Assert.Equal(SwipeSignal.FingersLeft, Three(300));
    }

    [Fact]
    public void Other_finger_counts_are_ignored()
    {
        Assert.Equal(SwipeSignal.None, _detector.Feed([new TouchContact(900, 300), new TouchContact(950, 300)]));
        Assert.Equal(SwipeSignal.None, _detector.Feed([new TouchContact(100, 300), new TouchContact(150, 300), new TouchContact(200, 300), new TouchContact(250, 300)]));
    }
}

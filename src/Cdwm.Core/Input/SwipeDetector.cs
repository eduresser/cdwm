namespace Cdwm.Core.Input;

public readonly record struct TouchContact(int X, int Y);

public enum SwipeSignal
{
    None,
    ThreeFingersDown,
    FingersLeft,
    FingersRight,
    FingersVertical,
}

// Recognises a horizontal three-finger swipe from touchpad frames. ThreeFingersDown comes with the first frame that has
// three fingers, before any movement, so a workspace can be made ready for Windows' own live swipe; the direction is
// reported once, as soon as it is clear, so the caller can judge it before Windows commits its switch.
public sealed class SwipeDetector
{
    public const int Fingers = 3;
    private const double MinTravel = 0.12;
    private const double HorizontalBias = 2.0;

    private readonly int _width;
    private readonly int _height;
    private bool _tracking;
    private bool _fired;
    private double _startX;
    private double _startY;

    public SwipeDetector(int width, int height)
    {
        _width = Math.Max(width, 1);
        _height = Math.Max(height, 1);
    }

    public SwipeSignal Feed(ReadOnlySpan<TouchContact> contacts)
    {
        if (contacts.Length == 0)
        {
            _tracking = false;
            _fired = false;
            return SwipeSignal.None;
        }

        if (contacts.Length != Fingers)
        {
            _tracking = false;
            return SwipeSignal.None;
        }

        double x = 0, y = 0;
        foreach (var c in contacts)
        {
            x += c.X;
            y += c.Y;
        }

        x /= Fingers * (double)_width;
        y /= Fingers * (double)_height;

        if (!_tracking)
        {
            _tracking = true;
            _startX = x;
            _startY = y;
            return SwipeSignal.ThreeFingersDown;
        }

        if (_fired)
            return SwipeSignal.None;

        var dx = x - _startX;
        var dy = (y - _startY) * _height / _width;
        if (Math.Abs(dx) >= MinTravel && Math.Abs(dx) >= HorizontalBias * Math.Abs(dy))
        {
            _fired = true;
            return dx < 0 ? SwipeSignal.FingersLeft : SwipeSignal.FingersRight;
        }

        if (Math.Abs(dy) >= MinTravel && Math.Abs(dy) >= HorizontalBias * Math.Abs(dx))
        {
            _fired = true;
            return SwipeSignal.FingersVertical;
        }

        return SwipeSignal.None;
    }
}

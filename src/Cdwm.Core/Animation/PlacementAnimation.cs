using Cdwm.Core.Geometry;

namespace Cdwm.Core.Animation;

public sealed class PlacementAnimation
{
    private readonly long _startMs;
    private readonly int _durationMs;

    public PlacementAnimation(Rect from, Rect to, long startMs, int durationMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        From = from;
        To = to;
        _startMs = startMs;
        _durationMs = durationMs;
    }

    public Rect From { get; }

    public Rect To { get; }

    public static double OutQuint(double t)
    {
        var clamped = Math.Clamp(t, 0.0, 1.0);
        return 1.0 - Math.Pow(1.0 - clamped, 5);
    }

    public bool IsDone(long nowMs) => nowMs - _startMs >= _durationMs;

    public Rect At(long nowMs)
    {
        if (IsDone(nowMs))
            return To;
        if (nowMs <= _startMs)
            return From;

        var eased = OutQuint((double)(nowMs - _startMs) / _durationMs);
        // Edges rather than position+size, so an edge that does not move stays put while the opposite one slides.
        return Rect.FromEdges(
            Lerp(From.X, To.X, eased),
            Lerp(From.Y, To.Y, eased),
            Lerp(From.Right, To.Right, eased),
            Lerp(From.Bottom, To.Bottom, eased));
    }

    public PlacementAnimation Retarget(Rect to, long nowMs, int durationMs) =>
        new(At(nowMs), to, nowMs, durationMs);

    private static int Lerp(int from, int to, double eased) =>
        (int)Math.Round(from + (to - from) * eased, MidpointRounding.AwayFromZero);
}

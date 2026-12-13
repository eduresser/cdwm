using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Sizing;

public readonly record struct PendingOverflow(TimeSpan Since, Size Observed, bool Wide, bool Tall)
{
    public TimeSpan Due => Since + MinimumLearner.Hold;
}

public readonly record struct LearnStep(Size Learned, PendingOverflow? Pending)
{
    public bool Changed(Size before) => Learned != before;
}

// Applications round to character cells and resize asynchronously, so only a clearly larger size counts,
// and only one still too big after the hold time.
public static class MinimumLearner
{
    public const int Slack = 40;
    public const int Jitter = 2;
    public static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(500);

    public static LearnStep Step(
        Size learned,
        PendingOverflow? pending,
        Size requested,
        Size observed,
        Size workArea,
        Size cappedDeclared,
        TimeSpan now)
    {
        var wide = observed.Width > requested.Width + Slack;
        var tall = observed.Height > requested.Height + Slack;

        if (!wide && !tall)
            return new LearnStep(Lowered(learned, observed), null);

        if (pending is not { } p || !SameOverflow(p, observed, wide, tall))
            return new LearnStep(learned, new PendingOverflow(now, observed, wide, tall));

        if (now - p.Since < Hold)
            return new LearnStep(learned, p);

        var width = learned.Width;
        var height = learned.Height;
        if (wide && observed.Width > width + 1)
            width = Math.Min(observed.Width, Cap(workArea.Width));
        if (tall && observed.Height > height + 1)
            height = Math.Min(observed.Height, Cap(workArea.Height));
        width = Math.Max(width, cappedDeclared.Width);
        height = Math.Max(height, cappedDeclared.Height);
        return new LearnStep(new Size(width, height), p);
    }

    public static int Cap(int areaLength) => areaLength * 3 / 4;

    private static bool SameOverflow(PendingOverflow p, Size observed, bool wide, bool tall) =>
        p.Wide == wide && p.Tall == tall &&
        (!wide || Math.Abs(p.Observed.Width - observed.Width) <= Jitter) &&
        (!tall || Math.Abs(p.Observed.Height - observed.Height) <= Jitter);

    private static Size Lowered(Size learned, Size observed) => new(
        observed.Width < learned.Width - Jitter ? observed.Width : learned.Width,
        observed.Height < learned.Height - Jitter ? observed.Height : learned.Height);
}

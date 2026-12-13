using Cdwm.Core.Geometry;
using Cdwm.Core.Windows;

namespace Cdwm.Core.Overlays;

public static class OutlineRules
{
    private const int Windows11SystemRadius = 8;
    private const int Windows11SmallRadius = 4;

    // Physical pixels at every scale.
    private const int NativeBorder = 1;

    public static OutlinePlan Plan(in OutlineInput input)
    {
        if (!input.Settings.ActiveHint || input.DragActive || input.DesktopSwitchActive || input.Selection is not { } selection)
            return OutlinePlan.Hidden;

        var scale = input.Scale > 0 ? input.Scale : 1.0;
        var stroke = Math.Max(1, Scaled(input.Settings.Thickness, scale));
        var color = input.Settings.Color ?? input.AccentColor;

        var target = RingFor(selection, input, scale, stroke, color);
        if (input.SwapOrigin is not { } origin)
            return new OutlinePlan(target, null);

        var marked = RingFor(origin, input, scale, stroke, color);
        if (marked is null)
            return new OutlinePlan(target, null);
        return marked == target ? new OutlinePlan(marked, null) : new OutlinePlan(marked, target);
    }

    private static Ring? RingFor(OutlineTarget t, in OutlineInput input, double scale, int stroke, uint color)
    {
        if (t.IsMinimized || t.IsMaximized || t.IsFullscreen || !t.OnCurrentDesktop)
            return null;
        if (TargetRect(t) is not { IsEmpty: false } rect)
            return null;

        // A window with a standard frame has a 1 px system border line, darker on the active window: the ring
        // covers it instead of running beside it.
        var overlap = t.Kind != SelectionKind.Group && t.HasStandardCaption ? NativeBorder : 0;
        var radius = Scaled(CornerRadius(t, input.Os), scale);
        var outerRadius = radius == 0 ? 0 : radius + stroke - overlap;
        var squareTop = t.Kind == SelectionKind.Stack && t.HasTabBar;
        return new Ring(rect.Inset(overlap - stroke), stroke, outerRadius, squareTop, color, t.Anchor);
    }

    // A group holds several windows, so it has no single preference and keeps the system corner.
    private static int CornerRadius(OutlineTarget t, OsFamily os)
    {
        if (os == OsFamily.Windows10)
            return 0;
        if (t.Kind == SelectionKind.Group)
            return Windows11SystemRadius;
        return t.Corner switch
        {
            CornerStyle.DoNotRound => 0,
            CornerStyle.RoundSmall => Windows11SmallRadius,
            _ => Windows11SystemRadius,
        };
    }

    // A window spilling over its slot is marked where it is actually drawn.
    private static Rect? TargetRect(OutlineTarget t)
    {
        if (t.Kind == SelectionKind.Group)
            return t.Slot;
        return (t.Slot, t.VisibleFrame) switch
        {
            ({ } slot, { } frame) when slot.Intersects(frame) => OutlineTarget.Union(slot, frame),
            ({ } slot, _) => slot,
            (null, { } frame) => frame,
            _ => null,
        };
    }

    private static int Scaled(int value, double scale) =>
        (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);
}

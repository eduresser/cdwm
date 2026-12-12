using Cdwm.Core.Geometry;

namespace Cdwm.Core.Overlays;

public static class TabBarLayout
{
    public const int MaxIconAreaWidth = 64;
    public const int MinActiveTabWidth = 140;
    public const int MinTabWidth = 38;
    public const int MinTabWidthForClose = 72;

    public static int BarHeight(Rect slot, int height, double scale) =>
        Math.Clamp(Scaled(height, scale), 0, Math.Max(0, slot.Height));

    public static Rect MemberRect(Rect slot, bool enabled, int height, double scale) =>
        enabled ? slot.Inset(0, BarHeight(slot, height, scale), 0, 0) : slot;

    // scrollOffset is the strip's current offset; it is kept when possible and moved just enough to show the active tab.
    public static TabBarPlan Plan(
        Rect slot, int memberCount, int activeIndex, bool enabled, int height, double scale, int scrollOffset = 0)
    {
        if (memberCount < 1)
            throw new ArgumentOutOfRangeException(nameof(memberCount), memberCount, "A stack has at least one member.");
        if (activeIndex < 0 || activeIndex >= memberCount)
            throw new ArgumentOutOfRangeException(nameof(activeIndex), activeIndex, $"Expected 0..{memberCount - 1}.");
        if (scale <= 0 || double.IsNaN(scale))
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "Scale must be positive.");

        if (!enabled)
            return TabBarPlan.None(slot);

        var barHeight = BarHeight(slot, height, scale);
        var bar = new Rect(slot.X, slot.Y, slot.Width, barHeight);
        var iconWidth = Math.Min(Scaled(MaxIconAreaWidth, scale), Math.Max(0, slot.Width) / 8);
        var iconArea = new Rect(slot.X, slot.Y, iconWidth, barHeight);
        var strip = new Rect(slot.X + iconWidth, slot.Y, Math.Max(0, slot.Width - iconWidth), barHeight);

        var widths = TabWidths(strip.Width, memberCount, activeIndex, scale, out var scrollable);
        var contentWidth = widths.Sum();
        var offset = scrollable ? ScrollIntoView(widths, activeIndex, strip.Width, scrollOffset) : 0;

        var closeMin = Scaled(MinTabWidthForClose, scale);
        var tabs = new TabSlot[memberCount];
        var x = strip.X - offset;
        for (var i = 0; i < memberCount; i++)
        {
            var isActive = i == activeIndex;
            tabs[i] = new TabSlot(i, new Rect(x, slot.Y, widths[i], barHeight), isActive, isActive && widths[i] >= closeMin);
            x += widths[i];
        }

        return new TabBarPlan(
            bar, slot.Inset(0, barHeight, 0, 0), iconArea, strip, tabs, scrollable, offset, contentWidth);
    }

    private static int[] TabWidths(int available, int count, int active, double scale, out bool scrollable)
    {
        var minActive = Scaled(MinActiveTabWidth, scale);
        var minOther = Scaled(MinTabWidth, scale);
        var widths = new int[count];

        if (available / count >= minActive)
        {
            SplitEvenly(widths, available, skip: -1);
            scrollable = false;
            return widths;
        }

        widths[active] = minActive;
        var others = count - 1;
        if (available - minActive >= others * minOther)
        {
            SplitEvenly(widths, available - minActive, skip: active);
            scrollable = false;
            return widths;
        }

        for (var i = 0; i < count; i++)
        {
            if (i != active)
                widths[i] = minOther;
        }

        scrollable = true;
        return widths;
    }

    private static void SplitEvenly(int[] widths, int total, int skip)
    {
        var count = skip < 0 ? widths.Length : widths.Length - 1;
        if (count == 0)
            return;

        var share = total / count;
        var remainder = total % count;
        for (var i = 0; i < widths.Length; i++)
        {
            if (i == skip)
                continue;
            widths[i] = share + (remainder-- > 0 ? 1 : 0);
        }
    }

    private static int ScrollIntoView(int[] widths, int active, int viewport, int requested)
    {
        var start = 0;
        for (var i = 0; i < active; i++)
            start += widths[i];
        var end = start + widths[active];
        var maxOffset = Math.Max(0, widths.Sum() - viewport);

        var offset = Math.Clamp(requested, 0, maxOffset);
        if (end > offset + viewport)
            offset = end - viewport;
        if (start < offset)
            offset = start;
        return Math.Clamp(offset, 0, maxOffset);
    }

    private static int Scaled(int value, double scale) => (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);
}

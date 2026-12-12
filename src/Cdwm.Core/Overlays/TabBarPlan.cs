using Cdwm.Core.Geometry;

namespace Cdwm.Core.Overlays;

// Rect is in screen coordinates with the strip's scroll offset already applied; it may extend past the strip.
public readonly record struct TabSlot(int Index, Rect Rect, bool IsActive, bool ShowsClose);

// Bar is null when the tab bar is off; members then use the whole slot.
public sealed record TabBarPlan(
    Rect? Bar,
    Rect MemberRect,
    Rect IconArea,
    Rect Strip,
    IReadOnlyList<TabSlot> Tabs,
    bool Scrollable,
    int ScrollOffset,
    int ContentWidth)
{
    public static TabBarPlan None(Rect slot) => new(null, slot, default, default, [], false, 0, 0);

    public bool IsShown => Bar is not null;
}

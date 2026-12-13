using Cdwm.Core.Geometry;
using Cdwm.Core.Windows;

namespace Cdwm.Core.Overlays;

public enum OsFamily
{
    Windows10,
    Windows11,
}

public enum SelectionKind
{
    Window,
    Stack,
    Group,
}

// Color is the user's hint colour (0xAARRGGBB); null means follow the Windows accent.
public readonly record struct OutlineSettings(bool ActiveHint, int Thickness, uint? Color)
{
    public static OutlineSettings Default => new(true, 2, null);
}

// Slot is null for floating windows. For a stack, Slot includes the tab bar strip.
public readonly record struct OutlineTarget(
    SelectionKind Kind,
    Rect? Slot,
    Rect? VisibleFrame,
    WindowId Anchor,
    bool HasStandardCaption = true,
    bool HasTabBar = false,
    bool IsMinimized = false,
    bool IsMaximized = false,
    bool IsFullscreen = false,
    bool OnCurrentDesktop = true,
    CornerStyle Corner = CornerStyle.Default)
{
    public static OutlineTarget Group(IReadOnlyList<Rect> childSlots, WindowId topmost)
    {
        ArgumentNullException.ThrowIfNull(childSlots);
        if (childSlots.Count == 0)
            throw new ArgumentException("A group needs at least one child slot.", nameof(childSlots));

        var bounds = childSlots[0];
        for (var i = 1; i < childSlots.Count; i++)
            bounds = Union(bounds, childSlots[i]);
        return new(SelectionKind.Group, bounds, null, topmost);
    }

    internal static Rect Union(Rect a, Rect b) => Rect.FromEdges(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));
}

// In swap mode Selection is the current target and SwapOrigin the marked node.
public readonly record struct OutlineInput(
    OutlineSettings Settings,
    uint AccentColor,
    OsFamily Os,
    double Scale,
    OutlineTarget? Selection,
    OutlineTarget? SwapOrigin = null,
    bool DragActive = false,
    bool DesktopSwitchActive = false);

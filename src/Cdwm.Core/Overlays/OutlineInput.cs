using Cdwm.Core.Geometry;

namespace Cdwm.Core.Overlays;

public enum OsFamily
{
    Windows10,
    Windows11,
}

// Color is the user's hint colour (0xAARRGGBB); null means follow the Windows accent.
public readonly record struct OutlineSettings(bool ActiveHint, uint? Color)
{
    public static OutlineSettings Default => new(true, null);
}

// The windows a hint marks: one window, or every window of a selected group. Anchor is the topmost of them.
public readonly record struct OutlineTarget(WindowId Anchor, WindowSet Members)
{
    public static OutlineTarget Window(WindowId window) => new(window, WindowSet.Of([window]));

    public static OutlineTarget Group(WindowId topmost, IEnumerable<WindowId> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        var set = WindowSet.Of(members);
        if (set.Items.IsEmpty)
            throw new ArgumentException("A group needs at least one window.", nameof(members));
        return new(topmost, set);
    }
}

// In swap mode Selection is the current target and SwapOrigin the marked node.
public readonly record struct OutlineInput(
    OutlineSettings Settings,
    uint AccentColor,
    OutlineTarget? Selection,
    OutlineTarget? SwapOrigin = null);

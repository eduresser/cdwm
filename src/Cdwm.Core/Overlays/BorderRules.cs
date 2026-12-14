using System.Collections.Immutable;
using Cdwm.Core.Geometry;

namespace Cdwm.Core.Overlays;

// Compares by content so unchanged scenes and plans can be skipped.
public readonly record struct WindowSet(ImmutableArray<WindowId> Items)
{
    public static WindowSet Of(IEnumerable<WindowId> windows) => new([.. windows.Distinct()]);

    public bool Contains(WindowId window) => !Items.IsDefault && Items.Contains(window);

    public ImmutableArray<WindowId>.Enumerator GetEnumerator() =>
        (Items.IsDefault ? ImmutableArray<WindowId>.Empty : Items).GetEnumerator();

    public bool Equals(WindowSet other) => Items.AsSpan().SequenceEqual(other.Items.AsSpan());

    public override int GetHashCode() => Items.IsDefault ? 0 : Items.Length;
}

// Argb is straight 0xAARRGGBB.
public readonly record struct BorderPlan(WindowSet Windows, uint Argb)
{
    public static BorderPlan Hidden => default;
}

// Windows 11 colours a window's own 1 px border, so the hint moves with the window instead of trailing it.
public static class BorderRules
{
    public static BorderPlan Plan(in OutlineInput input)
    {
        if (!input.Settings.ActiveHint || input.Selection is not { } selection)
            return BorderPlan.Hidden;

        var windows = input.SwapOrigin is { } origin
            ? selection.Members.Items.Concat(origin.Members.Items)
            : selection.Members.Items;
        return new BorderPlan(WindowSet.Of(windows), input.Settings.Color ?? input.AccentColor);
    }
}

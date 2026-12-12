using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

// Parent is set when the window's group survived its removal; Sibling when the group dissolved around it.
public sealed record RestoreMemory(
    Node? Parent,
    WindowId? Sibling,
    Axis Axis,
    int Index,
    IReadOnlyList<int> Sizes,
    SpaceKey Space)
{
    public static RestoreMemory Fresh(SpaceKey space) => new(null, null, Axis.Row, 0, [], space);
}

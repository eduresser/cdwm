using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.DragDrop;

// Nodes compare by reference, so two zones are equal only when they point at the same frozen node.
public abstract record DropZone
{
    private DropZone()
    {
    }

    public static DropZone Initial { get; } = new InitialZone();

    public sealed record InitialZone : DropZone;

    public sealed record InitialPlaceholder(FrozenNode Node) : DropZone;

    public sealed record WindowStack(FrozenNode Node) : DropZone;

    public sealed record WindowSplit(FrozenNode Node, Direction Direction) : DropZone;

    public sealed record GroupEdge(FrozenNode Group, Direction Direction) : DropZone;

    public sealed record GroupInterior(FrozenNode Group, int Index) : DropZone;
}

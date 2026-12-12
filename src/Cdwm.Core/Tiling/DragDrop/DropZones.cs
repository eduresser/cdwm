using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.DragDrop;

public static class DropZones
{
    public const int EdgeBand = 32;

    // Wider to leave than to enter, so the pointer does not flicker on the boundary.
    public const int EdgeBandHeld = 80;

    public static DropZone ZoneAt(FrozenTree tree, Point pointer, DropZone? held)
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (tree.Root is not { } root || !root.Rect.Contains(pointer))
            return DropZone.Initial;

        var node = root;
        while (true)
        {
            if (node.Kind == FrozenKind.Placeholder)
                return new DropZone.InitialPlaceholder(node);

            if (node.Kind != FrozenKind.Group || HasDropPlaceholderChild(node))
                break;

            // Edge bands come before descending: children fill their group, so its edges would be unreachable.
            var heldEdge = held is DropZone.GroupEdge edge && ReferenceEquals(edge.Group, node) ? edge.Direction : (Direction?)null;
            if (EdgeAt(node.Rect, pointer, heldEdge) is { } direction)
                return new DropZone.GroupEdge(node, direction);

            var child = node.Children.FirstOrDefault(c => c.Rect.Contains(pointer));
            if (child is null)
                return new DropZone.GroupInterior(node, InteriorIndex(node, pointer));
            node = child;
        }

        var target = node.Kind == FrozenKind.Group
            ? node.Children.FirstOrDefault(c => c.Kind == FrozenKind.Window) ?? node
            : node;
        return WindowZone(target, target.Drawn ?? node.Rect, pointer);
    }

    private static bool HasDropPlaceholderChild(FrozenNode group) =>
        group.Children.Any(c => c.Kind == FrozenKind.Placeholder && c.IsDropPlaceholder);

    // Carved left, top, right, bottom (a corner belongs to the band carved first) but tested left, right, top,
    // bottom, as KOSMIC does.
    private static Direction? EdgeAt(Rect rect, Point pointer, Direction? held)
    {
        int Band(Direction d) => held == d ? EdgeBandHeld : EdgeBand;

        var x = rect.X;
        var y = rect.Y;
        var w = rect.Width;
        var h = rect.Height;

        var l = Band(Direction.Left);
        var left = new Rect(x, y, l, h);
        x += l;
        w -= l;

        var t = Band(Direction.Up);
        var top = new Rect(x, y, w, t);
        y += t;
        h -= t;

        var r = Band(Direction.Right);
        var right = new Rect(x + w - r, y, r, h);
        w -= r;

        var b = Band(Direction.Down);
        var bottom = new Rect(x, y + h - b, w, b);

        if (left.Contains(pointer))
            return Direction.Left;
        if (right.Contains(pointer))
            return Direction.Right;
        if (top.Contains(pointer))
            return Direction.Up;
        if (bottom.Contains(pointer))
            return Direction.Down;
        return null;
    }

    private static int InteriorIndex(FrozenNode group, Point pointer)
    {
        for (var i = 0; i < group.Children.Count; i++)
        {
            var rect = group.Children[i].Rect;
            if (group.Axis == Axis.Row ? pointer.X < rect.X : pointer.Y < rect.Y)
                return Math.Max(0, i - 1);
        }

        return 0;
    }

    // Middle third in both axes stacks; otherwise the nearest edge as a fraction of the size, ties to top/bottom.
    private static DropZone WindowZone(FrozenNode target, Rect rect, Point pointer)
    {
        var thirdW = Round(rect.Width / 3.0);
        var thirdH = Round(rect.Height / 3.0);
        if (new Rect(rect.X + thirdW, rect.Y + thirdH, thirdW, thirdH).Contains(pointer))
            return new DropZone.WindowStack(target);

        double relX = pointer.X - rect.X;
        var (horizontal, fracX) = relX < rect.Width / 2.0
            ? (Direction.Left, relX / rect.Width)
            : (Direction.Right, 1 - relX / rect.Width);
        double relY = pointer.Y - rect.Y;
        var (vertical, fracY) = relY < rect.Height / 2.0
            ? (Direction.Up, relY / rect.Height)
            : (Direction.Down, 1 - relY / rect.Height);

        return new DropZone.WindowSplit(target, fracX < fracY ? horizontal : vertical);
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}

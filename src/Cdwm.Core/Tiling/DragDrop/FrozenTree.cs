using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.DragDrop;

public enum FrozenKind
{
    Group,
    Window,
    Placeholder,
}

// A detached copy of the layout as the drag found it: previews reshape the live tree, not the zones.
public sealed class FrozenNode
{
    private readonly List<FrozenNode> _children = [];

    internal FrozenNode(Node live, FrozenNode? parent, FrozenKind kind, Rect rect, Rect? drawn, bool isDropPlaceholder)
    {
        Live = live;
        Parent = parent;
        Kind = kind;
        Rect = rect;
        Drawn = drawn;
        IsDropPlaceholder = isDropPlaceholder;
    }

    public Node Live { get; }

    public FrozenNode? Parent { get; }

    public FrozenKind Kind { get; }

    public Rect Rect { get; }

    // Where an overflowing window is really drawn; that is what the pointer aims at.
    public Rect? Drawn { get; }

    public bool IsDropPlaceholder { get; }

    public Axis Axis { get; internal init; }

    public IReadOnlyList<int> Sizes { get; internal init; } = [];

    public IReadOnlyList<FrozenNode> Children => _children;

    internal void Add(FrozenNode child) => _children.Add(child);
}

public sealed class FrozenTree
{
    private FrozenTree(FrozenNode? root, string windowsKey)
    {
        Root = root;
        WindowsKey = windowsKey;
    }

    public FrozenNode? Root { get; }

    private string WindowsKey { get; }

    // A leaf holding no window is a placeholder; `dropPlaceholder` tells the drop slot apart from the original one.
    public static FrozenTree Capture(TilingTree tree, Func<WindowId, Rect?> drawn, Leaf? dropPlaceholder = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(drawn);
        var root = tree.Root is { } live ? Copy(live, null, drawn, dropPlaceholder) : null;
        return new FrozenTree(root, KeyOf(tree));
    }

    public FrozenNode? Find(Node live)
    {
        if (Root is null)
            return null;

        var pending = new Stack<FrozenNode>();
        pending.Push(Root);
        while (pending.TryPop(out var node))
        {
            if (ReferenceEquals(node.Live, live))
                return node;
            foreach (var child in node.Children)
                pending.Push(child);
        }

        return null;
    }

    // A window that opened or closed since the capture makes the frozen layout stale.
    public bool IsStaleFor(TilingTree tree) => KeyOf(tree) != WindowsKey;

    private static FrozenNode Copy(Node live, FrozenNode? parent, Func<WindowId, Rect?> drawn, Leaf? dropPlaceholder)
    {
        switch (live)
        {
            case Group group:
            {
                var node = new FrozenNode(group, parent, FrozenKind.Group, group.LastRect, null, false)
                {
                    Axis = group.Axis,
                    Sizes = [.. group.Sizes],
                };
                foreach (var child in group.Children)
                    node.Add(Copy(child, node, drawn, dropPlaceholder));
                return node;
            }

            case Leaf { Stack: null, Window: null } placeholder:
                return new FrozenNode(placeholder, parent, FrozenKind.Placeholder, placeholder.LastRect, null,
                    ReferenceEquals(placeholder, dropPlaceholder));

            case Leaf leaf:
            {
                // Stack members share the slot; only a lone window can overflow it.
                var rect = leaf is { IsStack: false, Window: { } window } ? drawn(window) : null;
                return new FrozenNode(leaf, parent, FrozenKind.Window, leaf.LastRect, rect, false);
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(live), live.GetType().Name, "Unknown tiling node type.");
        }
    }

    private static string KeyOf(TilingTree tree) =>
        string.Join('|', tree.Windows.Select(w => w.Value).Order());
}

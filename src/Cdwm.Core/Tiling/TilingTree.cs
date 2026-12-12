using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

public sealed class TilingTree
{
    public TilingTree(SpaceKey key = default) => Key = key;

    internal TilingTree(SpaceKey key, Node? root)
    {
        Key = key;
        Root = root;
    }

    public SpaceKey Key { get; }

    public Node? Root { get; internal set; }

    public IEnumerable<WindowId> Windows => Root?.Windows ?? [];

    public Leaf? LeafOf(WindowId window) =>
        Root?.Leaves().FirstOrDefault(leaf => leaf.Windows.Contains(window));

    public Group? ParentOf(Node node)
    {
        if (Root is not Group root)
            return null;

        var pending = new Stack<Group>();
        pending.Push(root);
        while (pending.TryPop(out var group))
        {
            foreach (var child in group.Children)
            {
                if (ReferenceEquals(child, node))
                    return group;
                if (child is Group inner)
                    pending.Push(inner);
            }
        }

        return null;
    }

    public bool Contains(Node node) => ReferenceEquals(Root, node) || ParentOf(node) is not null;

    public IReadOnlyList<(Leaf Leaf, Rect Rect)> Layout(Rect workArea, Gaps gaps) =>
        TreeLayout.Compute(Root, workArea, gaps);

    public void Insert(WindowId window, WindowId? focused, Rect area, Direction? from = null)
    {
        // A window in two leaves would leave a hole where the stale one used to be.
        if (LeafOf(window) is not null)
            Remove(window);

        var leaf = new Leaf(window);
        if (Root is null)
        {
            Root = leaf;
            return;
        }

        if (from is { } direction)
        {
            // The window enters from the side it came from: travelling right lands on the left edge.
            WrapRoot(leaf, direction.ToAxis(), newFirst: !direction.IsBefore(), area);
            return;
        }

        var anchor = focused is { } id ? LeafOf(id) : null;
        if (anchor is null)
        {
            WrapRoot(leaf, AxisByAspect(area), newFirst: false, area);
            return;
        }

        if (anchor.Stack is { } stack)
        {
            stack.Windows.Add(window);
            stack.Active = stack.Windows.Count - 1;
            return;
        }

        var slot = anchor.LastRect.IsEmpty ? area : anchor.LastRect;
        Wrap(anchor, leaf, AxisByAspect(slot), index: 1, slot);
    }

    public RestoreMemory Remove(WindowId window)
    {
        var leaf = LeafOf(window);
        if (leaf is null)
            return RestoreMemory.Fresh(Key);

        if (leaf.Stack is { Windows.Count: > 1 } stack)
        {
            Stacking.RemoveMember(stack, window);
            return RestoreMemory.Fresh(Key);
        }

        return RemoveNode(leaf);
    }

    public void Restore(WindowId window, RestoreMemory memory, WindowId? focused, Rect area)
    {
        if (LeafOf(window) is not null)
            Remove(window);

        if (memory.Space == Key && (TryRestoreIntoParent(window, memory) || TryRestoreBesideSibling(window, memory)))
            return;

        Insert(window, focused, area);
    }

    public void ToggleOrientation(Node focused) => TreeEdits.ToggleOrientation(this, focused);

    public Leaf ToggleStacking(Leaf focused, Rect area) => Stacking.Toggle(this, focused, area);

    public Leaf? Dissolve(Leaf focused, Rect area) => Stacking.Dissolve(this, focused, area);

    public void SetStackActive(Leaf stack, int index) => Stacking.SetActive(stack, index);

    public TreeAuditResult Audit(ISet<WindowId> alive) => TreeAudit.Run(this, alive);

    public TilingTree Clone()
    {
        var copies = new Dictionary<Node, Node>(ReferenceEqualityComparer.Instance);
        var root = Root is null ? null : Copy(Root, copies);
        foreach (var (original, copy) in copies)
        {
            if (original is Group source && copy is Group target)
                target.FocusPath.AddRange(source.FocusPath.Where(copies.ContainsKey).Select(node => copies[node]));
        }

        return new TilingTree(Key, root);
    }

    internal RestoreMemory RemoveNode(Node node)
    {
        var parent = ParentOf(node);
        if (parent is null)
        {
            if (ReferenceEquals(Root, node))
                Root = null;
            return RestoreMemory.Fresh(Key);
        }

        var index = parent.Children.IndexOf(node);
        var count = parent.Children.Count;
        var saved = parent.Sizes.Count == count
            ? parent.Sizes.ToList()
            : SizeVector.Even(parent.Sizes.Sum(), count);
        parent.FocusPath.RemoveAll(entry => ReferenceEquals(entry, node));
        parent.Children.RemoveAt(index);

        if (count > 2)
        {
            parent.Sizes.Clear();
            parent.Sizes.AddRange(saved);
            SizeVector.RemoveAt(parent.Sizes, index);
            return new RestoreMemory(parent, null, parent.Axis, index, saved, Key);
        }

        if (parent.Children.Count == 0)
        {
            RemoveNode(parent);
            return RestoreMemory.Fresh(Key);
        }

        // The survivor takes the dissolved group's index and size entry in the grandparent.
        var survivor = parent.Children[0];
        Replace(parent, survivor);
        WindowId? sibling = survivor.Windows.Select(id => (WindowId?)id).FirstOrDefault();
        return new RestoreMemory(null, sibling, parent.Axis, index, saved, Key);
    }

    private bool TryRestoreIntoParent(WindowId window, RestoreMemory memory)
    {
        if (memory.Parent is not Group parent || !Contains(parent) || parent.Children.Count == 0)
            return false;

        var count = parent.Children.Count;
        var length = parent.Sizes.Sum();
        if (parent.Sizes.Count != count)
        {
            parent.Sizes.Clear();
            parent.Sizes.AddRange(SizeVector.Even(length, count));
        }

        var leaf = new Leaf(window);
        if (parent.Axis == memory.Axis && memory.Sizes.Count == count + 1 && memory.Index >= 0 && memory.Index <= count)
        {
            var sizes = memory.Sizes.ToList();
            SizeVector.Rescale(sizes, length);
            parent.Children.Insert(memory.Index, leaf);
            parent.Sizes.Clear();
            parent.Sizes.AddRange(sizes);
            return true;
        }

        var index = Math.Clamp(memory.Index, 0, count);
        SizeVector.AddAt(parent.Sizes, index);
        parent.Children.Insert(index, leaf);
        return true;
    }

    private bool TryRestoreBesideSibling(WindowId window, RestoreMemory memory)
    {
        if (memory.Sibling is not { } sibling || LeafOf(sibling) is not { } anchor)
            return false;

        var group = Wrap(anchor, new Leaf(window), memory.Axis, Math.Clamp(memory.Index, 0, 1), anchor.LastRect);
        if (memory.Sizes.Count == 2)
        {
            var sizes = memory.Sizes.ToList();
            SizeVector.Rescale(sizes, group.Sizes.Sum());
            group.Sizes.Clear();
            group.Sizes.AddRange(sizes);
        }

        return true;
    }

    private void WrapRoot(Node added, Axis axis, bool newFirst, Rect area)
    {
        var root = Root!;
        Root = newFirst ? Group.Pair(axis, added, root, area) : Group.Pair(axis, root, added, area);
    }

    private Group Wrap(Node target, Node added, Axis axis, int index, Rect slot)
    {
        var parent = ParentOf(target);
        var group = index == 0 ? Group.Pair(axis, added, target, slot) : Group.Pair(axis, target, added, slot);
        if (parent is null)
            Root = group;
        else
            Swap(parent, target, group);
        return group;
    }

    internal void Replace(Node old, Node replacement)
    {
        var parent = ParentOf(old);
        if (parent is null)
            Root = replacement;
        else
            Swap(parent, old, replacement);
    }

    private static void Swap(Group parent, Node old, Node replacement)
    {
        parent.Children[parent.Children.IndexOf(old)] = replacement;
        for (var i = 0; i < parent.FocusPath.Count; i++)
        {
            if (ReferenceEquals(parent.FocusPath[i], old))
                parent.FocusPath[i] = replacement;
        }
    }

    private static Axis AxisByAspect(Rect rect) => rect.Width > rect.Height ? Axis.Row : Axis.Column;

    private static Node Copy(Node node, Dictionary<Node, Node> copies)
    {
        Node copy = node switch
        {
            Group group => new Group(group.Axis, group.Children.Select(child => Copy(child, copies)), group.Sizes),
            Leaf { Stack: { } stack } => new Leaf(new Stack(stack.Windows, stack.Active)),
            Leaf leaf => new Leaf(leaf.Window ?? default) { Window = leaf.Window },
            _ => throw new InvalidOperationException($"Unknown node type {node.GetType().Name}."),
        };
        copy.LastRect = node.LastRect;
        copies[node] = copy;
        return copy;
    }
}

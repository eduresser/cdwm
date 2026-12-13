using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Navigation;

public enum SwapOutcome
{
    Nothing,
    Swapped,
    Moved,
}

public sealed record SwapResult(SwapOutcome Kind, IReadOnlyList<SpaceKey> Changed)
{
    public static SwapResult Nothing { get; } = new(SwapOutcome.Nothing, []);
}

// A stack leaf with several tabs is marked or targeted through its active tab; a stack of one is a plain node.
public sealed class SwapSession
{
    private SwapSession(SpaceKey space, Node marked, WindowId? tab)
    {
        MarkedSpace = space;
        Marked = marked;
        MarkedTab = tab;
        TargetSpace = space;
        Target = marked;
    }

    public SpaceKey MarkedSpace { get; }

    public Node Marked { get; }

    public WindowId? MarkedTab { get; }

    public SpaceKey TargetSpace { get; private set; }

    // Null while an empty space is targeted.
    public Node? Target { get; private set; }

    public bool IsActive { get; private set; } = true;

    public static SwapSession? Begin(Space space, Node? marked)
    {
        ArgumentNullException.ThrowIfNull(space);
        if (marked is null || !space.TilingEnabled || !space.Tree.Contains(marked))
            return null;
        return new SwapSession(space.Key, marked, TabOf(marked));
    }

    // A node inside the marked subtree or holding it resolves to the marked node; a null target is only taken
    // for a space without tiled windows.
    public void Retarget(Space space, Node? target)
    {
        ArgumentNullException.ThrowIfNull(space);
        if (!IsActive || !space.TilingEnabled)
            return;

        if (target is null)
        {
            if (space.Tree.Root is not null)
                return;
        }
        else
        {
            if (!space.Tree.Contains(target))
                return;
            if (space.Key == MarkedSpace && Related(space.Tree, Marked, target))
                target = Marked;
        }

        TargetSpace = space.Key;
        Target = target;
    }

    public void Cancel() => IsActive = false;

    // Sizes stay with the slots: no parent's size vector is touched. rehome is told every window that changed space.
    public SwapResult Commit(Func<SpaceKey, Space> spaces, Action<WindowId, SpaceKey> rehome)
    {
        ArgumentNullException.ThrowIfNull(spaces);
        ArgumentNullException.ThrowIfNull(rehome);
        if (!IsActive)
            return SwapResult.Nothing;
        IsActive = false;

        var from = spaces(MarkedSpace);
        var to = spaces(TargetSpace);
        if (!from.Tree.Contains(Marked) || !to.TilingEnabled)
            return SwapResult.Nothing;

        if (MarkedTab is { } tab && !(Marked is Leaf { Stack: { } stack } && stack.Windows.Contains(tab)))
            return SwapResult.Nothing;
        var markedTab = TabOf(Marked);

        if (Target is null)
            return MoveInto(from, to, markedTab, rehome);

        var target = Target;
        if (!to.Tree.Contains(target) || (from == to && Related(from.Tree, Marked, target)))
            return SwapResult.Nothing;

        var targetTab = TabOf(target);
        var moves = new List<(WindowId Window, Space From, Space To)>();
        switch (markedTab, targetTab)
        {
            case (null, null):
                Exchange(from.Tree, Marked, to.Tree, target);
                moves.AddRange(Moves(Marked.Windows, from, to));
                moves.AddRange(Moves(target.Windows, to, from));
                break;
            case ({ } a, { } b):
                TradeTabs((Leaf)Marked, a, (Leaf)target, b);
                moves.AddRange(Moves([a], from, to));
                moves.AddRange(Moves([b], to, from));
                break;
            case ({ } a, null):
                moves.AddRange(TabMeetsNode((Leaf)Marked, a, from, target, to));
                break;
            case (null, { } b):
                moves.AddRange(TabMeetsNode((Leaf)target, b, to, Marked, from));
                break;
        }

        Rehome(moves, rehome);
        Settle(from, to);
        return new SwapResult(SwapOutcome.Swapped, from == to ? [from.Key] : [from.Key, to.Key]);
    }

    private SwapResult MoveInto(Space from, Space to, WindowId? tab, Action<WindowId, SpaceKey> rehome)
    {
        if (from == to || to.Tree.Root is not null)
            return SwapResult.Nothing;

        Node moved;
        if (tab is { } window)
        {
            Stacking.RemoveMember(((Leaf)Marked).Stack!, window);
            moved = new Leaf(window);
        }
        else
        {
            from.Tree.RemoveNode(Marked);
            moved = Marked;
        }

        to.Tree.Root = moved;
        Rehome(Moves(moved.Windows, from, to).ToList(), rehome);
        Settle(from, to);
        return new SwapResult(SwapOutcome.Moved, [from.Key, to.Key]);
    }

    // The node's windows take the tab's place in the stack; the tab becomes a window in the node's slot.
    private static IEnumerable<(WindowId, Space, Space)> TabMeetsNode(
        Leaf stackLeaf, WindowId tab, Space stackSpace, Node node, Space nodeSpace)
    {
        var stack = stackLeaf.Stack!;
        var windows = node.Windows.ToList();
        var standalone = new Leaf(tab);
        Put(nodeSpace.Tree, nodeSpace.Tree.ParentOf(node), node, standalone);
        SwapInPath(nodeSpace.Tree.ParentOf(standalone), node, standalone);

        var index = stack.Windows.IndexOf(tab);
        stack.Windows.RemoveAt(index);
        stack.Windows.InsertRange(index, windows);
        stack.Active = index;

        return Moves([tab], stackSpace, nodeSpace).Concat(Moves(windows, nodeSpace, stackSpace)).ToList();
    }

    private static void TradeTabs(Leaf first, WindowId a, Leaf second, WindowId b)
    {
        var i = first.Stack!.Windows.IndexOf(a);
        var j = second.Stack!.Windows.IndexOf(b);
        first.Stack.Windows[i] = b;
        second.Stack.Windows[j] = a;
    }

    private static void Exchange(TilingTree treeA, Node a, TilingTree treeB, Node b)
    {
        var parentA = treeA.ParentOf(a);
        var parentB = treeB.ParentOf(b);
        var indexA = parentA?.Children.IndexOf(a) ?? -1;
        var indexB = parentB?.Children.IndexOf(b) ?? -1;

        if (parentA is null)
            treeA.Root = b;
        else
            parentA.Children[indexA] = b;

        if (parentB is null)
            treeB.Root = a;
        else
            parentB.Children[indexB] = a;

        SwapInPath(parentA, a, b);
        if (!ReferenceEquals(parentA, parentB))
            SwapInPath(parentB, a, b);
    }

    private static void Put(TilingTree tree, Group? parent, Node old, Node replacement)
    {
        if (parent is null)
            tree.Root = replacement;
        else
            parent.Children[parent.Children.IndexOf(old)] = replacement;
    }

    private static void SwapInPath(Group? parent, Node a, Node b)
    {
        if (parent is null)
            return;
        for (var i = 0; i < parent.FocusPath.Count; i++)
        {
            if (ReferenceEquals(parent.FocusPath[i], a))
                parent.FocusPath[i] = b;
            else if (ReferenceEquals(parent.FocusPath[i], b))
                parent.FocusPath[i] = a;
        }
    }

    private static IEnumerable<(WindowId, Space, Space)> Moves(IEnumerable<WindowId> windows, Space from, Space to) =>
        from == to ? [] : windows.Select(window => (window, from, to)).ToList();

    // Least recent first, so each space's focus order among the moved windows survives.
    private static void Rehome(List<(WindowId Window, Space From, Space To)> moves, Action<WindowId, SpaceKey> rehome)
    {
        var ordered = moves
            .OrderByDescending(move => move.From.Focus.IndexOf(move.Window) is var index and >= 0 ? index : int.MaxValue)
            .ToList();
        foreach (var (window, from, to) in ordered)
        {
            var known = from.Focus.Remove(window);
            if (known)
                to.Focus.Touch(window);
            rehome(window, to.Key);
        }
    }

    private void Settle(Space from, Space to)
    {
        foreach (var space in new[] { from, to })
        {
            if (space.Selection is { } selected && !space.Tree.Contains(selected))
                space.Selection = null;
        }

        if (Marked is Group group)
            (from.Tree.Contains(group) ? from : to).Selection = group;
    }

    private static WindowId? TabOf(Node node) =>
        node is Leaf { Stack: { Windows.Count: > 1 } stack } ? stack.ActiveWindow : null;

    private static bool Related(TilingTree tree, Node a, Node b) => Within(tree, a, b) || Within(tree, b, a);

    private static bool Within(TilingTree tree, Node node, Node ancestor)
    {
        for (Node? current = node; current is not null; current = tree.ParentOf(current))
        {
            if (ReferenceEquals(current, ancestor))
                return true;
        }

        return false;
    }
}

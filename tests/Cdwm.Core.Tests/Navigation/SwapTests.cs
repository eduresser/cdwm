using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Manager;
using Cdwm.Core.Tests.Manager;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Navigation;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Tests.Navigation;

public class SwapTests
{
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);
    private static readonly WindowId T = new(4);
    private static readonly WindowId U = new(5);
    private static readonly WindowId W = new(6);
    private static readonly SpaceKey Left = new(Guid.Empty, "MON-1");
    private static readonly SpaceKey Right = new(Guid.Empty, "MON-2");
    private static readonly Rect Area = new(0, 0, 1400, 800);

    private static Space SpaceWith(SpaceKey key, Node? root, params WindowId[] recentFirst)
    {
        var space = new Space(key, tilingEnabled: true, (_, _) => new Size(400, 300));
        space.Tree.Root = root;
        foreach (var window in recentFirst.Reverse())
            space.Focus.Touch(window);
        return space;
    }

    private static SwapResult Commit(SwapSession session, params Space[] spaces) =>
        session.Commit(key => spaces.Single(s => s.Key == key), (_, _) => { });

    // row[ A 400 | G = column[ B, C ] 1000 ]
    private static (Space Space, Group Root, Leaf A, Group G, Leaf B) RowWithGroup()
    {
        var a = new Leaf(A);
        var b = new Leaf(B);
        var g = new Group(Axis.Column, [b, new Leaf(C)], [400, 400]);
        var root = new Group(Axis.Row, [a, g], [400, 1000]);
        var space = SpaceWith(Left, root, A);
        space.Tree.Layout(Area, new Gaps(0, 0));
        return (space, root, a, g, b);
    }

    [Fact]
    public void Committing_trades_a_window_and_a_group_while_the_sizes_stay_with_the_slots()
    {
        var (space, root, a, g, _) = RowWithGroup();
        var session = SwapSession.Begin(space, a)!;

        session.Retarget(space, g);
        var result = Commit(session, space);

        Assert.Equal(SwapOutcome.Swapped, result.Kind);
        Assert.Equal([Left], result.Changed);
        Assert.Equal<Node>([g, a], root.Children);
        Assert.Equal([400, 1000], root.Sizes);
        space.Tree.Layout(Area, new Gaps(0, 0));
        Assert.Equal(new Rect(0, 0, 400, 800), g.LastRect);
        Assert.Equal(new Rect(400, 0, 1000, 800), a.LastRect);
        Assert.Equal(SwapOutcome.Nothing, Commit(session, space).Kind);
    }

    [Fact]
    public void The_window_manager_swaps_on_commit_and_keeps_focus_on_the_marked_window()
    {
        var world = new ManagerFixture(CoreSettings.Defaults with { GapInner = 0, ActiveHint = false });
        var left = ManagerFixture.Window(1);
        var right = ManagerFixture.Window(2);
        world.Start(left, right);
        world.Focus(left);
        var act = (KeyAction action) => world.Handle(new ActionRequested(action));

        act(new KeyAction(ActionKind.SwapBegin));
        var picked = act(new KeyAction(ActionKind.SwapPick, Direction.Right));
        var committed = act(new KeyAction(ActionKind.SwapCommit));

        Assert.Empty(picked.OfType<PlaceWindow>());
        Assert.Empty(picked.OfType<FocusWindowCommand>());
        var places = ManagerFixture.Places(committed);
        Assert.Equal(new Rect(960, 0, 960, 1040), places[left.Id].VisibleFrame);
        Assert.Equal(new Rect(0, 0, 960, 1040), places[right.Id].VisibleFrame);
        Assert.Equal([new FocusWindowCommand(left.Id)], committed.OfType<FocusWindowCommand>());
    }

    [Fact]
    public void Targets_inside_or_around_the_marked_group_resolve_to_it_and_commit_nothing()
    {
        var (space, root, a, g, b) = RowWithGroup();
        foreach (var target in new Node[] { g, b, root })
        {
            var session = SwapSession.Begin(space, g)!;
            session.Retarget(space, a);
            session.Retarget(space, target);

            Assert.Same(g, session.Target);
            Assert.Equal(SwapOutcome.Nothing, Commit(session, space).Kind);
            Assert.Equal<Node>([a, g], root.Children);
            Assert.Equal<Node>([b, g.Children[1]], g.Children);
        }
    }

    [Fact]
    public void A_maximized_window_cannot_be_marked()
    {
        var (space, _, a, _, _) = RowWithGroup();

        space.Maximize(A);

        Assert.Null(SwapSession.Begin(space, space.Tree.LeafOf(A)));
        Assert.Null(SwapSession.Begin(space, a));
    }

    [Fact]
    public void Escape_cancels_and_the_later_release_swaps_nothing()
    {
        var world = new ManagerFixture();
        var left = ManagerFixture.Window(1);
        var right = ManagerFixture.Window(2);
        world.Start(left, right);
        world.Focus(left);
        var act = (ActionKind kind, Direction dir) => world.Handle(new ActionRequested(new KeyAction(kind, dir)));

        act(ActionKind.SwapBegin, default);
        act(ActionKind.SwapPick, Direction.Right);
        var cancelled = act(ActionKind.SwapCancel, default);
        var released = act(ActionKind.SwapCommit, default);

        Assert.Empty(cancelled.OfType<PlaceWindow>());
        Assert.Empty(released.OfType<PlaceWindow>());
        Assert.Empty(released.OfType<FocusWindowCommand>());
        Assert.Equal(ManagerFixture.Ids(left, right), world.SpaceOf(left).Tree.Windows);
    }

    [Fact]
    public void Swapping_across_spaces_exchanges_slots_and_window_ownership()
    {
        var a = new Leaf(A);
        var c = new Leaf(C);
        var b = new Leaf(B);
        var first = SpaceWith(Left, new Group(Axis.Row, [a, c], [700, 700]), A, C);
        var second = SpaceWith(Right, b, B);
        var homes = new Dictionary<WindowId, SpaceKey>();
        var session = SwapSession.Begin(first, a)!;

        session.Retarget(second, b);
        var result = session.Commit(key => key == Left ? first : second, (w, key) => homes[w] = key);

        Assert.Equal(SwapOutcome.Swapped, result.Kind);
        Assert.Equal([Left, Right], result.Changed);
        Assert.Equal<Node>([b, c], ((Group)first.Tree.Root!).Children);
        Assert.Same(a, second.Tree.Root);
        Assert.Equal(new Dictionary<WindowId, SpaceKey> { [A] = Right, [B] = Left }, homes);
        Assert.Equal([B, C], first.Focus.Windows);
        Assert.Equal([A], second.Focus.Windows);
    }

    [Fact]
    public void The_window_manager_swaps_with_a_window_on_the_monitor_to_the_right()
    {
        var world = new ManagerFixture(CoreSettings.Defaults with { GapInner = 0, ActiveHint = false });
        var a = ManagerFixture.Window(1);
        var b = ManagerFixture.Window(2, new Rect(2200, 100, 800, 600));
        world.Start([a, b], foreground: a.Id, monitors: [ManagerFixture.Primary, ManagerFixture.Secondary]);
        world.Focus(a);
        var act = (ActionKind kind, Direction dir) => world.Handle(new ActionRequested(new KeyAction(kind, dir)));

        act(ActionKind.SwapBegin, default);
        act(ActionKind.SwapPick, Direction.Right);
        var places = ManagerFixture.Places(act(ActionKind.SwapCommit, default));

        Assert.Equal(ManagerFixture.Key(ManagerFixture.Desktop1, ManagerFixture.Secondary), world.SpaceOf(a).Key);
        Assert.Equal(ManagerFixture.Key(ManagerFixture.Desktop1), world.SpaceOf(b).Key);
        Assert.Equal(new Rect(1920, 0, 1920, 1040), places[a.Id].VisibleFrame);
        Assert.Equal(new Rect(0, 0, 1920, 1040), places[b.Id].VisibleFrame);
    }

    [Fact]
    public void A_tab_trades_with_a_window_by_taking_its_slot_while_the_window_joins_the_stack()
    {
        var stack = new Leaf(new Stack([A, T, C], active: 1));
        var w = new Leaf(W);
        var root = new Group(Axis.Row, [stack, w], [700, 700]);
        var space = SpaceWith(Left, root, T);
        var session = SwapSession.Begin(space, stack)!;

        session.Retarget(space, w);
        Assert.Equal(SwapOutcome.Swapped, Commit(session, space).Kind);

        Assert.Equal([A, W, C], stack.Stack!.Windows);
        Assert.Equal(1, stack.Stack.Active);
        Assert.Same(stack, root.Children[0]);
        Assert.Equal(T, ((Leaf)root.Children[1]).Window);
    }

    [Fact]
    public void Two_tabs_trade_stacks_and_both_stacks_keep_their_active_index()
    {
        var first = new Leaf(new Stack([A, T], active: 1));
        var second = new Leaf(new Stack([U, B], active: 0));
        var space = SpaceWith(Left, new Group(Axis.Row, [first, second], [700, 700]), T);
        var session = SwapSession.Begin(space, first)!;

        session.Retarget(space, second);
        Commit(session, space);

        Assert.Equal([A, U], first.Stack!.Windows);
        Assert.Equal([T, B], second.Stack!.Windows);
        Assert.Equal(1, first.Stack.Active);
        Assert.Equal(0, second.Stack.Active);
    }

    [Fact]
    public void An_empty_space_receives_the_marked_subtree_and_a_space_with_windows_cannot_be_targeted_empty()
    {
        var a = new Leaf(A);
        var c = new Leaf(C);
        var first = SpaceWith(Left, new Group(Axis.Row, [a, c], [700, 700]), A, C);
        var empty = SpaceWith(Right, null);
        var homes = new Dictionary<WindowId, SpaceKey>();
        var session = SwapSession.Begin(first, a)!;

        session.Retarget(empty, null);
        session.Retarget(first, null);
        Assert.Equal(Right, session.TargetSpace);
        var result = session.Commit(key => key == Left ? first : empty, (w, key) => homes[w] = key);

        Assert.Equal(SwapOutcome.Moved, result.Kind);
        Assert.Same(c, first.Tree.Root);
        Assert.Same(a, empty.Tree.Root);
        Assert.Equal(new Dictionary<WindowId, SpaceKey> { [A] = Right }, homes);
    }
}

using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Manager;
using Cdwm.Core.Windows;
using Cdwm.Core.Workspaces;
using static Cdwm.Core.Tests.Manager.ManagerFixture;

namespace Cdwm.Core.Tests.Manager;

public class ManagerWorkspaceMoveTests
{
    private static readonly WindowSnapshot A = Window(1);
    private static readonly WindowSnapshot B = Window(2);
    private static readonly WindowSnapshot C = Window(3);
    private static readonly WindowSnapshot D = Window(4);
    private static readonly Guid Created = new("44444444-4444-4444-4444-444444444444");

    private static readonly ActionRequested MoveNext = new(new KeyAction(ActionKind.MoveToNextWorkspace));
    private static readonly ActionRequested Next = new(new KeyAction(ActionKind.NextWorkspace));

    private static ManagerFixture TwoBesideOneAhead()
    {
        var world = new ManagerFixture();
        world.Start(
            [A, B, C, D], foreground: null,
            desktopOf: new Dictionary<WindowId, Guid> { [A.Id] = Desktop1, [B.Id] = Desktop1, [C.Id] = Desktop2, [D.Id] = Desktop3 });
        world.Focus(A);
        return world;
    }

    private static ManagerFixture TwoOnTheOnlyDesktop()
    {
        var world = new ManagerFixture();
        world.Start(A, B);
        world.Handle(new DesktopsChanged(new DesktopLayout([new DesktopInfo(Desktop1, null)], 0), Caps));
        world.Focus(A);
        return world;
    }

    private static DesktopLayout WithCreated(int current) =>
        new([new DesktopInfo(Desktop1, null), new DesktopInfo(Created, null)], current);

    private static Rect Slot(ManagerFixture world, Guid desktop, WindowSnapshot window) =>
        world.Space(desktop).Tree.LeafOf(window.Id)!.LastRect;

    [Fact]
    public void A_floating_window_has_no_slot_to_move_so_a_horizontal_move_sends_it_to_the_neighbouring_workspace()
    {
        var world = TwoBesideOneAhead();
        world.Handle(new ActionRequested(new KeyAction(ActionKind.ToggleFloating)));
        Assert.Equal(WindowState.Floating, world.Manager.View.StateOf(A.Id));

        var moved = world.Handle(new ActionRequested(new KeyAction(ActionKind.Move, Direction.Right)));

        var plan = Assert.Single(moved.OfType<RunDesktopPlan>()).Plan;
        Assert.Contains(new MoveWindowToDesktop(A.Id, new DesktopRef.Existing(Desktop2)), plan.Ops);
        Assert.Empty(world.Handle(new ActionRequested(new KeyAction(ActionKind.Move, Direction.Up))).OfType<RunDesktopPlan>());
    }

    [Fact]
    public void Moving_to_an_existing_workspace_places_the_window_inside_the_plan_and_the_waiting_ones_once_shown()
    {
        var world = TwoBesideOneAhead();

        var moved = world.Handle(MoveNext);

        var places = Places(moved);
        var aSlot = Slot(world, Desktop2, A);
        var cSlot = Slot(world, Desktop2, C);
        Assert.Equal(Slot(world, Desktop1, B), places[B.Id].VisibleFrame);
        Assert.Equal(world.Space(Desktop1).Tree.Root!.LastRect, places[B.Id].VisibleFrame);
        Assert.True(places[B.Id].Animate);
        Assert.False(places.ContainsKey(C.Id));
        Assert.False(places.ContainsKey(A.Id));
        Assert.Null(aSlot.Intersection(cSlot));
        var target = new DesktopRef.Existing(Desktop2);
        Assert.Equal<DesktopOp>(
            [new MoveWindowToDesktop(A.Id, target), new PlaceWindowOp(A.Id, aSlot), new SwitchDesktop(target), new FocusWindow(A.Id)],
            Assert.Single(moved.OfType<RunDesktopPlan>()).Plan.Ops);
        var scene = (OverlayScene)Assert.Single(moved.OfType<UpdateOverlays>()).Model;
        Assert.Null(scene.Selection);

        var switched = world.Handle(new DesktopsChanged(Layout(1), Caps));
        var reported = world.Handle(new WindowDesktopChanged(A.Id, Desktop2));
        var echoed = world.Handle(new LocationChanged(A.Id, aSlot));

        var shown = Places(switched);
        Assert.Equal(cSlot, shown[C.Id].VisibleFrame);
        Assert.False(shown.ContainsKey(A.Id));
        Assert.Empty(reported.OfType<PlaceWindow>());
        Assert.Empty(echoed.OfType<PlaceWindow>());
        Assert.Equal(aSlot, Slot(world, Desktop2, A));
        Assert.Equal(Ids(C, A).ToHashSet(), world.Space(Desktop2).Tree.Windows.ToHashSet());
    }

    [Fact]
    public void Windows_waiting_on_the_target_land_at_once_when_the_switch_shows_them()
    {
        var world = TwoBesideOneAhead();
        world.Handle(new DesktopsChanged(Layout(1), Caps));
        world.Handle(new DesktopsChanged(Layout(0), Caps));
        world.Focus(A);

        world.Handle(MoveNext);
        var shown = Places(world.Handle(new DesktopsChanged(Layout(1), Caps)));

        Assert.Equal(Slot(world, Desktop2, C), shown[C.Id].VisibleFrame);
        Assert.False(shown[C.Id].Animate);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Moving_past_the_end_lays_out_the_old_workspace_and_places_the_window_on_the_whole_new_area(bool reportedFirst)
    {
        var world = TwoOnTheOnlyDesktop();

        var moved = world.Handle(MoveNext);

        var whole = Places(moved)[B.Id].VisibleFrame;
        Assert.Equal(world.Space(Desktop1).Tree.Root!.LastRect, whole);
        Assert.Equal(Ids(B), world.Space(Desktop1).Tree.Windows);
        var created = new DesktopRef.Created();
        Assert.Equal<DesktopOp>(
            [new CreateDesktop(1), new MoveWindowToDesktop(A.Id, created), new PlaceWindowOp(A.Id, whole), new SwitchDesktop(created), new FocusWindow(A.Id)],
            Assert.Single(moved.OfType<RunDesktopPlan>()).Plan.Ops);

        CoreEvent report = new WindowDesktopChanged(A.Id, Created);
        CoreEvent layout = new DesktopsChanged(WithCreated(1), Caps);
        var first = world.Handle(reportedFirst ? report : layout);
        var second = world.Handle(reportedFirst ? layout : report);

        Assert.Empty(first.OfType<PlaceWindow>());
        Assert.Empty(second.OfType<PlaceWindow>());
        Assert.Equal(Key(Created), world.SpaceOf(A).Key);
        Assert.Equal(Ids(A), world.Space(Created).Tree.Windows);
        Assert.Equal(whole, Slot(world, Created, A));
        Assert.Equal([Key(Desktop1), Key(Created)], world.Manager.View.Spaces.OrderBy(k => k.DesktopId).ToList());
    }

    [Fact]
    public void A_window_still_on_its_desktop_after_a_failed_plan_is_tiled_back_into_the_old_workspace()
    {
        var world = TwoOnTheOnlyDesktop();
        world.Handle(MoveNext);

        var back = world.Handle(new ReconcileSnapshot(
            [A, B], new Dictionary<WindowId, Guid> { [A.Id] = Desktop1, [B.Id] = Desktop1 }, LeftButtonDown: false));

        var places = Places(back);
        Assert.Equal(Key(Desktop1), world.SpaceOf(A).Key);
        Assert.Equal(Ids(A, B).ToHashSet(), world.Space(Desktop1).Tree.Windows.ToHashSet());
        Assert.Equal(Slot(world, Desktop1, A), places[A.Id].VisibleFrame);
        Assert.Equal(Slot(world, Desktop1, B), places[B.Id].VisibleFrame);
        Assert.Equal([Key(Desktop1)], world.Manager.View.Spaces.ToList());
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_window_Windows_activates_on_another_desktop_gets_the_focus_and_the_outline_there(bool switchSeenFirst)
    {
        var world = new ManagerFixture();
        world.Start(
            [A, C, D], foreground: A.Id,
            desktopOf: new Dictionary<WindowId, Guid> { [A.Id] = Desktop1, [C.Id] = Desktop2, [D.Id] = Desktop2 });
        world.Handle(new DesktopsChanged(Layout(1), Caps));
        world.Focus(D);
        world.Handle(new DesktopsChanged(Layout(0), Caps));
        world.Focus(A);

        CoreEvent switched = new DesktopsChanged(Layout(1), Caps);
        CoreEvent activated = new ForegroundChanged(C);
        var commands = world.Handle(switchSeenFirst ? switched : activated)
            .Concat(world.Handle(switchSeenFirst ? activated : switched)).ToList();

        Assert.Equal(C.Id, world.Manager.View.Focused);
        Assert.Equal(C.Id, world.Space(Desktop2).Focus.Windows[0]);
        var scene = (OverlayScene)commands.OfType<UpdateOverlays>().Last().Model;
        Assert.Equal(C.Id, scene.Selection?.Anchor);
        Assert.Empty(commands.OfType<RunDesktopPlan>());
        // Seen first, the switch alone cannot know which window Windows activated, so it refocuses the latest one.
        if (!switchSeenFirst)
            Assert.Empty(commands.OfType<FocusWindowCommand>());
    }

    [Fact]
    public void The_outline_hides_with_the_switch_request_and_returns_on_the_new_desktop_once_the_switch_is_seen()
    {
        var world = TwoBesideOneAhead();

        var requested = world.Handle(Next);

        Assert.Contains(Assert.Single(requested.OfType<RunDesktopPlan>()).Plan.Ops, op => op is SwitchDesktop);
        var hidden = (OverlayScene)Assert.Single(requested.OfType<UpdateOverlays>()).Model;
        Assert.Null(hidden.Selection);
        Assert.Null(hidden.SwapOrigin);

        world.Time.Advance(TimeSpan.FromMilliseconds(300));
        Assert.Empty(world.Focus(C).OfType<UpdateOverlays>());
        Assert.Empty(world.Handle(new DesktopsChanged(Layout(0), Caps)).OfType<UpdateOverlays>());

        var switched = world.Handle(new DesktopsChanged(Layout(1), Caps));

        var shown = (OverlayScene)Assert.Single(switched.OfType<UpdateOverlays>()).Model;
        Assert.Equal(C.Id, shown.Selection?.Anchor);
    }

    [Fact]
    public void Without_an_observed_switch_the_outline_returns_on_the_same_window_after_the_timeout()
    {
        var world = TwoBesideOneAhead();
        world.Handle(Next);

        world.Time.Advance(TimeSpan.FromMilliseconds(1400));
        Assert.Empty(world.Manager.Tick().OfType<UpdateOverlays>());
        world.Time.Advance(TimeSpan.FromMilliseconds(100));
        var back = world.Manager.Tick();

        var scene = (OverlayScene)Assert.Single(back.OfType<UpdateOverlays>()).Model;
        Assert.Equal(A.Id, scene.Selection?.Anchor);
    }

    [Fact]
    public void Tab_bars_hide_as_a_switch_starts_and_return_when_the_switch_back_is_seen()
    {
        var world = TwoBesideOneAhead();
        world.Handle(new ActionRequested(new KeyAction(ActionKind.ToggleStacking)));

        var away = world.Handle(Next);
        Assert.Empty(((OverlayScene)Assert.Single(away.OfType<UpdateOverlays>()).Model).Stacks);
        world.Handle(new DesktopsChanged(Layout(1), Caps));
        world.Focus(C);

        var back = world.Handle(new ActionRequested(new KeyAction(ActionKind.PreviousWorkspace)));
        Assert.All(back.OfType<UpdateOverlays>(), u => Assert.Empty(((OverlayScene)u.Model).Stacks));

        var seen = world.Handle(new DesktopsChanged(Layout(0), Caps));

        var shown = (OverlayScene)Assert.Single(seen.OfType<UpdateOverlays>()).Model;
        Assert.Contains(A.Id, Assert.Single(shown.Stacks).Members);
    }

    [Fact]
    public void Without_an_observed_switch_the_tab_bar_returns_after_the_timeout()
    {
        var world = TwoBesideOneAhead();
        world.Handle(new ActionRequested(new KeyAction(ActionKind.ToggleStacking)));
        world.Handle(Next);

        world.Time.Advance(TimeSpan.FromMilliseconds(1500));
        var back = world.Manager.Tick();

        var scene = (OverlayScene)Assert.Single(back.OfType<UpdateOverlays>()).Model;
        Assert.Contains(A.Id, Assert.Single(scene.Stacks).Members);
    }

    [Fact]
    public void A_swipe_toward_an_existing_neighbour_is_left_to_windows()
    {
        var world = TwoBesideOneAhead();

        var commands = world.Handle(new ActionRequested(new KeyAction(ActionKind.SwipeNextWorkspace)));

        Assert.Empty(commands.OfType<RunDesktopPlan>());
    }

    [Fact]
    public void A_swipe_past_the_last_occupied_workspace_creates_one()
    {
        var world = TwoBesideOneAhead();
        world.Handle(new DesktopsChanged(Layout(2), Caps));

        var commands = world.Handle(new ActionRequested(new KeyAction(ActionKind.SwipeNextWorkspace)));

        Assert.Contains(Assert.Single(commands.OfType<RunDesktopPlan>()).Plan.Ops, op => op is CreateDesktop);
    }

    [Fact]
    public void Fingers_landing_on_the_last_occupied_workspace_create_the_next_one_without_switching()
    {
        var world = TwoBesideOneAhead();
        world.Handle(new DesktopsChanged(Layout(2), Caps));

        var commands = world.Handle(new ActionRequested(new KeyAction(ActionKind.SwipePrepareWorkspaces)));

        var ops = Assert.Single(commands.OfType<RunDesktopPlan>()).Plan.Ops;
        Assert.Contains(ops, op => op is CreateDesktop);
        Assert.DoesNotContain(ops, op => op is SwitchDesktop);
    }

    [Fact]
    public void Fingers_landing_on_a_middle_workspace_create_nothing()
    {
        var world = TwoBesideOneAhead();
        world.Handle(new DesktopsChanged(Layout(1), Caps));

        var commands = world.Handle(new ActionRequested(new KeyAction(ActionKind.SwipePrepareWorkspaces)));

        Assert.Empty(commands.OfType<RunDesktopPlan>());
    }

    [Fact]
    public void A_swipe_back_from_a_middle_workspace_is_left_to_windows()
    {
        var world = TwoBesideOneAhead();
        world.Handle(new DesktopsChanged(Layout(1), Caps));

        var commands = world.Handle(new ActionRequested(new KeyAction(ActionKind.SwipePreviousWorkspace)));

        Assert.Empty(commands.OfType<RunDesktopPlan>());
    }
}

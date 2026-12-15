using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Manager;
using Cdwm.Core.Windows;
using Cdwm.Core.Workspaces;
using static Cdwm.Core.Tests.Manager.ManagerFixture;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Tests.Manager;

public class ManagerRobustnessTests
{
    private static readonly WindowSnapshot A = Window(1);
    private static readonly WindowSnapshot B = Window(2);
    private static readonly WindowSnapshot C = Window(3);

    private static readonly Rect LeftHalf = new(0, 0, 960, 1040);
    private static readonly Rect RightHalf = new(960, 0, 960, 1040);

    private static ManagerFixture ExactWorld() => new(CoreSettings.Defaults with { GapInner = 0, ActiveHint = false });

    private static ReconcileSnapshot Alive(bool buttonDown, params WindowSnapshot[] windows) =>
        new(windows, windows.ToDictionary(w => w.Id, _ => Desktop1), buttonDown);

    private static IEnumerable<WindowId> Placed(IEnumerable<Command> commands) =>
        commands.OfType<PlaceWindow>().Select(p => p.Window);

    [Fact]
    public void A_late_report_of_an_earlier_own_placement_changes_nothing()
    {
        var world = ExactWorld();
        world.Start(A);
        var reconcileDue = world.Manager.NextDue;
        Assert.Equal(LeftHalf, Places(world.Handle(new WindowShown(B, Desktop1)))[A.Id].VisibleFrame);
        world.Time.Advance(TimeSpan.FromMilliseconds(300));

        var late = world.Handle(new LocationChanged(A.Id, new Rect(0, 0, 1920, 1040)));
        var current = world.Handle(new LocationChanged(A.Id, new Rect(1, 0, 960, 1040)));

        Assert.All(late.Concat(current), c => Assert.IsType<UpdateOverlays>(c));
        Assert.Equal(reconcileDue, world.Manager.NextDue);
        Assert.Equal(Ids(A, B), world.Space(Desktop1).Tree.Windows);
    }

    [Fact]
    public void Reconcile_is_requested_every_one_and_a_half_seconds_and_within_120_ms_of_a_drift()
    {
        var world = ExactWorld();
        world.Start(A, B);
        var start = world.Time.Now;

        // The first-placement check finds both windows in place and places nothing.
        world.Time.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Empty(world.Manager.Tick().OfType<PlaceWindow>());
        Assert.Equal(start.AddMilliseconds(1500), world.Manager.NextDue);

        world.Time.Advance(TimeSpan.FromMilliseconds(1100));
        Assert.Single(world.Manager.Tick().OfType<CollectReconcileSnapshot>());
        Assert.Equal(start.AddMilliseconds(3000), world.Manager.NextDue);

        world.Time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Empty(world.Handle(new LocationChanged(A.Id, new Rect(300, 200, 700, 500))));
        var drifted = world.Time.Now;
        Assert.Equal(drifted.AddMilliseconds(120), world.Manager.NextDue);

        world.Time.Advance(TimeSpan.FromMilliseconds(120));
        Assert.Single(world.Manager.Tick().OfType<CollectReconcileSnapshot>());
        Assert.Equal(world.Time.Now.AddMilliseconds(1500), world.Manager.NextDue);
    }

    [Fact]
    public void A_window_that_lays_itself_out_again_after_its_first_placement_is_put_back_once()
    {
        var world = ExactWorld();
        world.Start(A);
        world.Handle(new LocationChanged(A.Id, new Rect(10, 10, 1500, 900)));

        world.Time.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Equal(new Rect(0, 0, 1920, 1040), Places(world.Manager.Tick())[A.Id].VisibleFrame);

        world.Handle(new LocationChanged(A.Id, new Rect(10, 10, 1500, 900)));
        world.Time.Advance(TimeSpan.FromMilliseconds(400));
        Assert.DoesNotContain(A.Id, Places(world.Manager.Tick()).Keys);
    }

    private static readonly Rect Refused = new(0, 0, 1200, 1040);

    // A tiled alone, then B opens: A slides to the left half (animated, lands 550 ms later) and B is placed at once.
    private static (ManagerFixture World, DateTimeOffset Landed) SlideAIntoLeftHalf()
    {
        var world = ExactWorld();
        world.Start(A);
        world.Time.Advance(TimeSpan.FromMilliseconds(1500));
        world.Manager.Tick();
        world.Time.Advance(TimeSpan.FromMilliseconds(100));

        var placed = world.Handle(new WindowShown(B, Desktop1));
        var slide = Places(placed)[A.Id];
        Assert.Equal((LeftHalf, true), (slide.VisibleFrame, slide.Animate));
        var landed = world.Time.Now.AddMilliseconds(slide.DurationMs + 200);

        world.Time.Advance(TimeSpan.FromMilliseconds(100));
        world.Handle(new LocationChanged(A.Id, Refused));
        world.Time.Advance(TimeSpan.FromMilliseconds(50));
        Assert.Single(world.Manager.Tick().OfType<CollectReconcileSnapshot>());
        world.Handle(Alive(false, Window(1, Refused), Window(2, RightHalf)));
        return (world, landed);
    }

    private static IReadOnlyList<Command> CheckDue(ManagerFixture world, DateTimeOffset due, Rect frameOfA)
    {
        // B's first-placement check falls in between and finds it in place.
        while (world.Manager.NextDue < due)
        {
            world.Time.Now = world.Manager.NextDue!.Value;
            Assert.Empty(world.Manager.Tick());
        }

        Assert.Equal(due, world.Manager.NextDue);
        world.Time.Now = due;
        Assert.Single(world.Manager.Tick().OfType<CollectReconcileSnapshot>());
        return world.Handle(Alive(false, Window(1, frameOfA), Window(2, RightHalf)));
    }

    [Fact]
    public void A_refused_slot_is_learned_and_laid_out_again_within_700_ms_of_landing_without_sliding_back_first()
    {
        var (world, landed) = SlideAIntoLeftHalf();

        Assert.Empty(CheckDue(world, landed.AddMilliseconds(150), Refused).OfType<PlaceWindow>());

        var relaid = Places(CheckDue(world, landed.AddMilliseconds(650), Refused));
        Assert.Equal(Refused, world.Space(Desktop1).Tree.LeafOf(A.Id)!.LastRect);
        var place = Assert.Single(relaid.Values);
        Assert.Equal((B.Id, new Rect(1200, 0, 720, 1040)), (place.Window, place.VisibleFrame));
    }

    [Fact]
    public void A_window_that_takes_its_slot_late_but_within_the_hold_teaches_nothing()
    {
        var (world, landed) = SlideAIntoLeftHalf();
        Assert.Empty(CheckDue(world, landed.AddMilliseconds(150), Refused).OfType<PlaceWindow>());

        world.Time.Now = landed.AddMilliseconds(400);
        world.Handle(new LocationChanged(A.Id, LeftHalf));

        Assert.Empty(CheckDue(world, landed.AddMilliseconds(650), LeftHalf).OfType<PlaceWindow>());
        Assert.Equal(LeftHalf, world.Space(Desktop1).Tree.LeafOf(A.Id)!.LastRect);
    }

    [Fact]
    public void An_ignored_window_that_becomes_a_normal_window_when_its_title_changes_is_tiled()
    {
        var world = ExactWorld();
        world.Start(A);
        var early = Window(9, style: WindowStyles.Visible | WindowStyles.Popup);
        Assert.Empty(Places(world.Handle(new WindowShown(early, Desktop1))));

        var ready = Places(world.Handle(new TitleChanged(early with { Style = AppStyle }, Desktop1)));

        Assert.Equal(RightHalf, ready[early.Id].VisibleFrame);
        Assert.Equal([A.Id, early.Id], world.Space(Desktop1).Tree.Windows);
    }

    [Fact]
    public void A_tiled_window_that_turns_fixed_size_after_showing_keeps_its_slot_and_its_neighbours_stay_put()
    {
        var world = ExactWorld();
        world.Start(A, B);
        var fixedSize = B with { Style = AppStyle & ~(WindowStyles.ThickFrame | WindowStyles.MaximizeBox) };

        world.Handle(Alive(false, A, B));
        var commands = world.Handle(Alive(false, A, fixedSize));

        Assert.Equal(WindowState.Tiled, world.Manager.View.StateOf(B.Id));
        Assert.Empty(Places(commands));
        Assert.Equal([A.Id, B.Id], world.Space(Desktop1).Tree.Windows);
    }

    [Fact]
    public void A_reconcile_removes_dead_windows_without_a_hole_and_tiles_unknown_ones()
    {
        var world = ExactWorld();
        world.Start(A, B, C);
        var d = Window(4);

        var commands = world.Handle(Alive(false, A, C, d));

        Assert.False(world.Manager.IsTracked(B.Id));
        var tree = world.Space(Desktop1).Tree;
        Assert.Equal(Ids(A, C, d).OrderBy(w => w.Value), tree.Windows.OrderBy(w => w.Value));
        var slots = tree.Root!.Leaves().Select(l => l.LastRect).ToList();
        Assert.Equal(1920L * 1040, slots.Sum(r => (long)r.Width * r.Height));
        Assert.All(slots, r => Assert.True(Primary.WorkArea.Contains(r), $"{r}"));
        Assert.Equal([A.Id, C.Id, d.Id], Places(commands).Keys.OrderBy(w => w.Value));
    }

    [Fact]
    public void A_collapsing_tree_places_each_window_once_and_skips_windows_already_in_place()
    {
        var world = ExactWorld();
        world.Start(A, B, C);
        Assert.Equal(new Rect(960, 0, 960, 520), world.Space(Desktop1).Tree.LeafOf(B.Id)!.LastRect);
        world.Handle(new LocationChanged(A.Id, new Rect(0, 0, 961, 1040)));

        var commands = world.Handle(new WindowDestroyed(C.Id));

        var place = Assert.Single(Places(commands).Values);
        Assert.Equal((B.Id, RightHalf, false), (place.Window, place.VisibleFrame, place.RestoreFirst));
    }

    [Fact]
    public void A_drag_whose_end_was_lost_is_finished_by_a_reconcile_once_the_button_is_up_for_a_second()
    {
        var world = ExactWorld();
        world.Start(A, B);
        var moved = new Rect(100, 80, 960, 1040);
        world.Handle(new MoveSizeStarted(A.Id));
        world.Handle(new LocationChanged(A.Id, moved));
        var dragged = Window(1, moved);

        world.Time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Empty(Placed(world.Handle(Alive(false, dragged, Window(2, RightHalf)))));
        Assert.Equal(A.Id, world.Manager.View.DraggedWindow);

        world.Time.Advance(TimeSpan.FromMilliseconds(600));
        var commands = world.Handle(Alive(false, dragged, Window(2, RightHalf)));

        Assert.Null(world.Manager.View.DraggedWindow);
        Assert.Equal(LeftHalf, Places(commands)[A.Id].VisibleFrame);
        var next = world.Handle(new WindowShown(C, Desktop1));
        Assert.Contains(C.Id, Placed(next));
    }

    [Fact]
    public void A_held_button_keeps_a_quiet_drag_alive()
    {
        var world = ExactWorld();
        world.Start(A, B);
        world.Handle(new MoveSizeStarted(A.Id));

        world.Time.Advance(TimeSpan.FromSeconds(3));
        world.Handle(Alive(true, A, B));

        Assert.Equal(A.Id, world.Manager.View.DraggedWindow);
    }

    [Fact]
    public void A_second_drag_end_is_ignored_and_a_new_drag_start_finishes_the_one_in_progress()
    {
        var world = ExactWorld();
        world.Start(A, B);
        var moved = new Rect(100, 80, 960, 1040);
        world.Handle(new MoveSizeStarted(A.Id));
        world.Handle(new LocationChanged(A.Id, moved));

        Assert.Equal(LeftHalf, Places(world.Handle(new MoveSizeEnded(A.Id)))[A.Id].VisibleFrame);
        Assert.Empty(world.Handle(new MoveSizeEnded(A.Id)));

        world.Handle(new MoveSizeStarted(A.Id));
        world.Handle(new LocationChanged(A.Id, moved));
        var handover = world.Handle(new MoveSizeStarted(B.Id));

        Assert.Equal(LeftHalf, Places(handover)[A.Id].VisibleFrame);
        Assert.Equal(B.Id, world.Manager.View.DraggedWindow);
        Assert.Equal(Ids(A, B), world.Space(Desktop1).Tree.Windows);
    }

    [Fact]
    public void Neighbours_follow_a_mouse_resize_at_most_every_33_ms_and_the_dragged_window_is_placed_only_on_release()
    {
        var world = ExactWorld();
        world.Start(A, B);
        var during = new List<Command>();
        world.Handle(new MoveSizeStarted(A.Id));

        var first = world.Handle(new LocationChanged(A.Id, new Rect(0, 0, 1060, 1040)));
        Assert.Equal(new PlaceWindow(B.Id, new Rect(1060, 0, 860, 1040), false), Assert.Single(first.OfType<PlaceWindow>()));
        during.AddRange(first);

        world.Time.Advance(TimeSpan.FromMilliseconds(10));
        Assert.Empty(Placed(world.Handle(new LocationChanged(A.Id, new Rect(0, 0, 1260, 1040)))));
        Assert.Equal(world.Time.Now.AddMilliseconds(23), world.Manager.NextDue);

        world.Time.Advance(TimeSpan.FromMilliseconds(23));
        var follow = world.Manager.Tick();
        Assert.Equal(new PlaceWindow(B.Id, new Rect(1260, 0, 660, 1040), false), Assert.Single(follow.OfType<PlaceWindow>()));
        during.AddRange(follow);

        world.Time.Advance(TimeSpan.FromMilliseconds(7));
        during.AddRange(world.Handle(new LocationChanged(A.Id, new Rect(0, 0, 1660, 1040))));
        world.Time.Advance(TimeSpan.FromMilliseconds(10));
        Assert.DoesNotContain(A.Id, Placed(during));
        Assert.Equal(2, Placed(during).Count());

        var release = Places(world.Handle(new MoveSizeEnded(A.Id)));

        Assert.Equal(2, release.Count);
        Assert.Equal(new Rect(0, 0, 1560, 1040), release[A.Id].VisibleFrame);
        Assert.Equal(new Rect(1560, 0, 360, 1040), release[B.Id].VisibleFrame);
        Assert.Empty(world.Manager.Tick().OfType<PlaceWindow>());
    }

    [Fact]
    public void Empty_desktops_are_removed_after_the_switch_settles_but_kept_until_the_drop_of_a_drag()
    {
        foreach (var dragging in new[] { false, true })
        {
            var world = ExactWorld();
            world.Start([A], foreground: A.Id, desktopOf: new Dictionary<WindowId, Guid> { [A.Id] = Desktop2 });
            world.Handle(new DesktopsChanged(Layout(1), Caps));
            if (dragging)
                world.Handle(new MoveSizeStarted(A.Id));

            world.Time.Advance(TimeSpan.FromMilliseconds(700));
            var settled = world.Manager.Tick();

            var expected = new WorkspacePlan([new RemoveDesktop(Desktop3, Desktop2), new RemoveDesktop(Desktop1, Desktop2)]);
            if (!dragging)
            {
                Assert.Equal(expected.Ops, Assert.Single(settled.OfType<RunDesktopPlan>()).Plan.Ops);
                continue;
            }

            Assert.Empty(settled.OfType<RunDesktopPlan>());
            world.Time.Advance(TimeSpan.FromSeconds(2));
            Assert.Empty(world.Manager.Tick().OfType<RunDesktopPlan>());
            var drop = world.Handle(new MoveSizeEnded(A.Id));
            Assert.Equal(expected.Ops, Assert.Single(drop.OfType<RunDesktopPlan>()).Plan.Ops);
        }
    }

    [Fact]
    public void Task_view_waits_for_the_removal_of_empty_desktops_and_launches_at_once_when_there_are_none()
    {
        var world = ExactWorld();
        world.Start([A], foreground: A.Id, desktopOf: new Dictionary<WindowId, Guid> { [A.Id] = Desktop2 });
        world.Handle(new DesktopsChanged(Layout(1), Caps));
        world.Time.Advance(TimeSpan.FromMilliseconds(700));

        var open = world.Handle(new ActionRequested(new KeyAction(ActionKind.OpenTaskView)));

        var run = Assert.Single(open.OfType<RunDesktopPlan>());
        Assert.Equal(LaunchKind.TaskView, run.ThenLaunch);
        Assert.Equal<DesktopOp>([new RemoveDesktop(Desktop3, Desktop2), new RemoveDesktop(Desktop1, Desktop2)], run.Plan.Ops);
        Assert.Empty(open.OfType<LaunchApp>());

        world.Handle(new DesktopsChanged(new DesktopLayout([Layout(1).Desktops[1]], 0), Caps));
        var again = world.Handle(new ActionRequested(new KeyAction(ActionKind.OpenTaskView)));

        Assert.Empty(again.OfType<RunDesktopPlan>());
        Assert.Equal(LaunchKind.TaskView, Assert.Single(again.OfType<LaunchApp>()).Kind);
    }

    private static ManagerFixture StackOfAAndCBesideB()
    {
        var world = ExactWorld();
        world.Start(A, B);
        world.Focus(A);
        world.Handle(new ActionRequested(new KeyAction(ActionKind.ToggleStacking)));
        world.Focus(C);
        world.Handle(new WindowShown(C, Desktop1));
        Assert.Equal(Ids(A, C), world.Space(Desktop1).Tree.LeafOf(C.Id)!.Stack!.Windows);
        return world;
    }

    private static IReadOnlyList<Command> DragBy(ManagerFixture world, WindowSnapshot window, int dx, int dy)
    {
        var frame = world.Manager.View.Windows.Get(window.Id)!.Frame;
        var moved = new Rect(frame.X + dx, frame.Y + dy, frame.Width, frame.Height);
        world.Handle(new LocationChanged(window.Id, moved));
        world.Handle(new DragMoved(window.Id, moved.Center));
        return world.Handle(new MoveSizeEnded(window.Id));
    }

    [Fact]
    public void A_drag_right_after_a_tab_tear_off_carries_only_that_tab_and_the_rest_of_the_stack_stays_tiled()
    {
        var world = StackOfAAndCBesideB();
        var tree = world.Space(Desktop1).Tree;

        world.Handle(new TabTearOffRequested(C.Id));
        world.Time.Advance(TimeSpan.FromMilliseconds(1500));
        var start = world.Handle(new MoveSizeStarted(C.Id));

        Assert.DoesNotContain(C.Id, Placed(start));
        Assert.Equal(new Rect(0, 0, 480, 1040), tree.LeafOf(A.Id)!.LastRect);
        Assert.Equal(Ids(A), tree.LeafOf(A.Id)!.Stack!.Windows);

        var frame = world.Manager.View.Windows.Get(C.Id)!.Frame;
        world.Handle(new LocationChanged(C.Id, new Rect(frame.X + 40, frame.Y + 30, frame.Width, frame.Height)));
        Assert.Equal(DragMode.Move, world.Manager.View.DragMode);
        Assert.Equal(Ids(A), tree.LeafOf(A.Id)!.Stack!.Windows);

        DragBy(world, C, 60, 40);

        Assert.Null(world.Manager.View.DraggedWindow);
        Assert.Equal(Ids(A), tree.LeafOf(A.Id)!.Stack!.Windows);
        Assert.False(tree.LeafOf(C.Id)!.IsStack);
        Assert.Equal(Ids(A, B, C).OrderBy(w => w.Value), tree.Windows.OrderBy(w => w.Value));
    }

    [Fact]
    public void A_drag_without_a_tear_off_or_starting_two_seconds_after_it_carries_the_whole_stack()
    {
        foreach (var tornAt in new TimeSpan?[] { null, TimeSpan.FromMilliseconds(2100) })
        {
            var world = StackOfAAndCBesideB();
            var tree = world.Space(Desktop1).Tree;
            if (tornAt is { } delay)
            {
                world.Handle(new TabTearOffRequested(C.Id));
                world.Time.Advance(delay);
            }

            world.Handle(new MoveSizeStarted(C.Id));
            var frame = world.Manager.View.Windows.Get(C.Id)!.Frame;
            world.Handle(new LocationChanged(C.Id, new Rect(frame.X + 40, frame.Y + 30, frame.Width, frame.Height)));
            Assert.Equal(DragMode.Move, world.Manager.View.DragMode);
            Assert.Null(tree.LeafOf(A.Id));

            DragBy(world, C, 60, 40);

            Assert.Equal(Ids(A, C), tree.LeafOf(A.Id)!.Stack!.Windows);
            Assert.Same(tree.LeafOf(A.Id), tree.LeafOf(C.Id));
        }
    }

    private static bool OffEveryMonitor(ManagerFixture world, Rect rect) =>
        world.Manager.MonitorList.All(m => rect.Right <= m.Bounds.X || rect.X >= m.Bounds.Right);

    private static void StartMovingStack(ManagerFixture world, out IReadOnlyList<Command> moved)
    {
        world.Handle(new MoveSizeStarted(C.Id));
        var frame = world.Manager.View.Windows.Get(C.Id)!.Frame;
        moved = world.Handle(new LocationChanged(C.Id, new Rect(frame.X + 40, frame.Y + 30, frame.Width, frame.Height)));
        Assert.Equal(DragMode.Move, world.Manager.View.DragMode);
    }

    [Fact]
    public void Dragging_a_stack_parks_the_hidden_members_off_screen_and_drops_them_into_the_stack_s_new_slot()
    {
        var world = StackOfAAndCBesideB();
        var before = world.Manager.View.Windows.Get(A.Id)!.Frame;

        StartMovingStack(world, out var moved);

        var parked = Places(moved)[A.Id].VisibleFrame;
        Assert.True(OffEveryMonitor(world, parked), $"{parked} is on a monitor");
        Assert.Equal((before.Width, before.Height), (parked.Width, parked.Height));

        DragBy(world, C, 60, 40);

        var stackSlot = world.Manager.View.Windows.Get(C.Id)!.Frame;
        Assert.Equal(stackSlot, world.Manager.View.Windows.Get(A.Id)!.Frame);
        Assert.False(OffEveryMonitor(world, stackSlot));
    }

    [Fact]
    public void A_stack_drag_that_turns_into_a_resize_brings_the_parked_members_back()
    {
        var world = StackOfAAndCBesideB();
        var before = world.Manager.View.Windows.Get(A.Id)!.Frame;
        StartMovingStack(world, out _);

        var frame = world.Manager.View.Windows.Get(C.Id)!.Frame;
        var resized = world.Handle(new LocationChanged(C.Id, frame with { Width = frame.Width - 100 }));

        Assert.Equal(DragMode.Resize, world.Manager.View.DragMode);
        Assert.False(OffEveryMonitor(world, Places(resized)[A.Id].VisibleFrame));
        Assert.Equal(before.Y, Places(resized)[A.Id].VisibleFrame.Y);
    }
}

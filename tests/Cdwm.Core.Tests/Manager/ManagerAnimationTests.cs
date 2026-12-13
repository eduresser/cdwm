using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Manager;
using Cdwm.Core.Windows;
using static Cdwm.Core.Tests.Manager.ManagerFixture;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Tests.Manager;

public class ManagerAnimationTests
{
    private static readonly WindowSnapshot A = Window(1);
    private static readonly WindowSnapshot B = Window(2);
    private static readonly WindowSnapshot C = Window(3);

    private static readonly Rect LeftHalf = new(0, 0, 960, 1040);
    private static readonly Rect RightHalf = new(960, 0, 960, 1040);

    private static readonly CoreSettings Exact = CoreSettings.Defaults with { GapInner = 0, ActiveHint = false };

    private static ManagerFixture SideBySide(CoreSettings? settings = null)
    {
        var world = new ManagerFixture(settings ?? Exact);
        world.Start(A, B);
        world.Focus(A);
        return world;
    }

    private static IReadOnlyList<Command> MoveRight(ManagerFixture world) =>
        world.Handle(new ActionRequested(new KeyAction(ActionKind.Move, Direction.Right)));

    [Fact]
    public void A_keyboard_move_slides_both_already_placed_windows_to_their_new_slots()
    {
        var world = SideBySide();

        var places = Places(MoveRight(world));

        Assert.Equal(new PlaceWindow(A.Id, RightHalf, false, Animate: true, DurationMs: 350), places[A.Id]);
        Assert.Equal(new PlaceWindow(B.Id, LeftHalf, false, Animate: true, DurationMs: 350), places[B.Id]);
    }

    [Fact]
    public void A_new_window_lands_at_once_while_the_neighbour_it_squeezes_slides()
    {
        var world = new ManagerFixture(Exact);
        world.Start(A);

        var places = Places(world.Handle(new WindowShown(B, Desktop1)));

        Assert.Equal(new PlaceWindow(A.Id, LeftHalf, false, Animate: true, DurationMs: 350), places[A.Id]);
        Assert.Equal(new PlaceWindow(B.Id, RightHalf, false, Animate: false), places[B.Id]);
    }

    [Fact]
    public void Neighbours_follow_a_mouse_resize_at_once()
    {
        var world = SideBySide();
        world.Handle(new MoveSizeStarted(A.Id));

        var follow = world.Handle(new LocationChanged(A.Id, new Rect(0, 0, 1060, 1040)));

        Assert.Equal(new PlaceWindow(B.Id, new Rect(1060, 0, 860, 1040), false), Assert.Single(follow.OfType<PlaceWindow>()));
    }

    [Fact]
    public void The_drop_of_a_mouse_drag_slides_the_window_into_its_slot()
    {
        var world = SideBySide();
        world.Handle(new MoveSizeStarted(A.Id));
        var moved = new Rect(40, 30, 960, 1040);
        Assert.Empty(world.Handle(new LocationChanged(A.Id, moved)).OfType<PlaceWindow>());
        world.Handle(new DragMoved(A.Id, moved.Center));

        var drop = Places(world.Handle(new MoveSizeEnded(A.Id)));

        Assert.Equal(new PlaceWindow(A.Id, LeftHalf, false, Animate: true, DurationMs: 350), drop[A.Id]);
    }

    [Fact]
    public void Restoring_a_maximized_window_into_its_slot_is_not_animated()
    {
        var world = new ManagerFixture(Exact);
        world.Start(A, B);
        world.Handle(new MaximizeChanged(Window(2, maximized: true)));

        var places = Places(world.Handle(new WindowShown(C, Desktop1)));

        Assert.True(places[B.Id].RestoreFirst);
        Assert.False(places[B.Id].Animate);
    }

    [Fact]
    public void With_animations_off_every_placement_is_instant_also_after_a_runtime_settings_change()
    {
        var off = SideBySide(Exact with { Animations = false });
        Assert.All(MoveRight(off).OfType<PlaceWindow>(), p => Assert.False(p.Animate));

        var on = SideBySide();
        on.Handle(new SettingsChanged(Exact with { AnimationDuration = 0 }));
        var places = MoveRight(on).OfType<PlaceWindow>().ToList();
        Assert.Equal(2, places.Count);
        Assert.All(places, p => Assert.False(p.Animate));
    }

    [Fact]
    public void Positions_reported_while_a_window_slides_are_neither_re_placed_nor_read_as_drift()
    {
        var world = SideBySide();
        MoveRight(world);
        var due = world.Manager.NextDue;

        world.Time.Advance(TimeSpan.FromMilliseconds(100));
        var early = world.Handle(new LocationChanged(A.Id, new Rect(300, 0, 960, 1040)));
        world.Time.Advance(TimeSpan.FromMilliseconds(100));
        var snapshot = world.Handle(new ReconcileSnapshot(
            [A with { VisibleFrame = new Rect(700, 0, 960, 1040) }, B with { VisibleFrame = new Rect(200, 0, 960, 1040) }],
            new Dictionary<WindowId, Guid> { [A.Id] = Desktop1, [B.Id] = Desktop1 },
            false));
        Assert.Equal(due, world.Manager.NextDue);
        world.Time.Advance(TimeSpan.FromMilliseconds(300));
        var late = world.Handle(new LocationChanged(B.Id, new Rect(200, 0, 960, 1040)));

        Assert.Empty(early.Concat(snapshot).Concat(late).OfType<PlaceWindow>());
        Assert.Equal(RightHalf, world.Manager.View.Windows.Get(A.Id)!.Frame);
    }

    [Fact]
    public void A_move_off_the_slot_after_the_slide_has_landed_is_handled_as_drift()
    {
        var world = SideBySide();
        MoveRight(world);

        world.Time.Advance(TimeSpan.FromMilliseconds(600));
        world.Manager.Tick();
        Assert.Empty(world.Handle(new LocationChanged(A.Id, new Rect(1100, 200, 700, 500))).OfType<PlaceWindow>());

        Assert.Equal(world.Time.Now.AddMilliseconds(120), world.Manager.NextDue);
    }
}

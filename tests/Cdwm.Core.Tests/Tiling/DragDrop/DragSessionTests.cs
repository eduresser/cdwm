using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.DragDrop;

namespace Cdwm.Core.Tests.Tiling.DragDrop;

public class DragSessionTests
{
    private static readonly Rect Area = new(0, 0, 1000, 500);
    private static readonly Gaps NoGaps = new(0, 0);
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);

    private static (Space Space, Group Root) Row(int[] sizes, params Node[] children)
    {
        var space = new Space(default, true, (_, _) => new Size(400, 300));
        var root = new Group(Axis.Row, children, sizes) { LastRect = Area };
        space.Tree.Root = root;
        space.Tree.Layout(Area, NoGaps);
        return (space, root);
    }

    private static DragSession Start(Space space, WindowId window, DragOptions? options = null)
    {
        var session = DragSession.Start(space, window, options ?? new DragOptions(Area, NoGaps), out _);
        Assert.NotNull(session);
        return session;
    }

    private static Rect RectOf(Space space, WindowId window) => space.Tree.LeafOf(window)!.LastRect;

    [Fact]
    public void Leaving_the_original_slot_waits_500_ms_later_zones_150_ms_and_a_third_zone_restarts_the_wait()
    {
        var (space, _) = Row([500, 500], new Leaf(A), new Leaf(B));
        var session = Start(space, A);

        Assert.Equal(DragUpdate.None, session.PointerMoved(new Point(900, 250), 0));
        Assert.Equal(DragUpdate.None, session.Tick(499));
        Assert.Equal(new Rect(500, 0, 500, 500), RectOf(space, B));

        var committed = session.Tick(500);
        Assert.True(committed.LayoutChanged);
        Assert.Equal(new Rect(500, 0, 500, 500), committed.Preview);
        Assert.Equal(new Rect(0, 0, 500, 500), RectOf(space, B));

        // Frozen B still spans 500..1000: its upper part, then its lower part.
        session.PointerMoved(new Point(750, 60), 1000);
        Assert.Equal(1150, session.NextDueMs);
        session.PointerMoved(new Point(750, 440), 1100);
        Assert.Equal(DragUpdate.None, session.Tick(1150));
        Assert.Equal(DragUpdate.None, session.Tick(1249));

        var third = session.Tick(1250);
        Assert.True(third.LayoutChanged);
        Assert.Equal(new Rect(0, 250, 1000, 250), third.Preview);
        Assert.Equal(new Rect(0, 0, 1000, 250), RectOf(space, B));
    }

    [Fact]
    public void Returning_to_the_original_slot_restores_the_old_arrangement_and_sizes()
    {
        var (space, root) = Row([200, 500, 300], new Leaf(A), new Leaf(B), new Leaf(C));
        var session = Start(space, B);

        session.PointerMoved(new Point(950, 250), 0);
        session.Tick(500);
        Assert.Equal(2, root.Children.Count);

        session.PointerMoved(new Point(450, 250), 600);
        var back = session.Tick(750);
        Assert.Equal(new Rect(200, 0, 500, 500), back.Preview);
        Assert.Equal([200, 500, 300], root.Sizes);

        var drop = session.Finish(800)!;
        Assert.Equal(new Rect(200, 0, 500, 500), drop.Slot);
        Assert.Equal(new Rect(0, 0, 200, 500), RectOf(space, A));
        Assert.Equal(new Rect(700, 0, 300, 500), RectOf(space, C));
    }

    [Fact]
    public void Returning_to_a_slot_whose_group_dissolved_rebuilds_the_pair_with_its_sizes()
    {
        var (space, _) = Row([300, 700], new Leaf(A), new Leaf(B));
        var session = Start(space, B);

        session.PointerMoved(new Point(150, 250), 0);
        session.Tick(500);
        Assert.IsType<Leaf>(space.Tree.Root);

        session.PointerMoved(new Point(600, 250), 600);
        session.Tick(750);
        session.Finish(800);

        Assert.Equal([300, 700], ((Group)space.Tree.Root!).Sizes);
        Assert.Equal(new Rect(300, 0, 700, 500), RectOf(space, B));
    }

    [Fact]
    public void Release_places_the_window_once_in_the_committed_slot_and_snap_is_overridden_for_500_ms()
    {
        var (space, _) = Row([250, 250, 500], new Leaf(A), new Leaf(B), new Leaf(C));
        var session = Start(space, C);

        session.PointerMoved(new Point(230, 250), 0);
        session.Tick(500);
        var drop = session.Finish(1000)!;

        Assert.Equal(C, drop.Window);
        Assert.Equal(new Rect(250, 0, 250, 500), drop.Slot);
        Assert.Equal(drop.Slot, RectOf(space, C));
        Assert.Null(session.Finish(1001));
        Assert.All(space.Tree.Root!.Leaves(), leaf => Assert.NotNull(leaf.Window));

        Assert.True(drop.ShouldOverrideSnap(1200, maximized: true, drop.Slot));
        Assert.True(drop.ShouldOverrideSnap(1500, maximized: false, new Rect(0, 0, 500, 500)));
        Assert.False(drop.ShouldOverrideSnap(1200, maximized: false, drop.Slot));
        Assert.False(drop.ShouldOverrideSnap(1501, maximized: true, drop.Slot));
    }

    [Fact]
    public void Release_before_the_dwell_still_drops_into_the_zone_under_the_pointer()
    {
        var (space, _) = Row([500, 500], new Leaf(A), new Leaf(B));
        var session = Start(space, A);

        session.PointerMoved(new Point(900, 250), 0);
        var drop = session.Finish(100)!;

        Assert.Equal(new Rect(500, 0, 500, 500), drop.Slot);
        Assert.Equal(new Rect(0, 0, 500, 500), RectOf(space, B));
    }

    [Fact]
    public void Joining_a_stack_previews_the_whole_target_and_activates_the_dragged_stack_window_below_the_bar()
    {
        var gaps = new Gaps(8, 0);
        var (space, _) = Row([500, 500], new Leaf(A), new Leaf(new Stack([B, C], active: 0)));
        space.Tree.Layout(Area, gaps);
        var options = new DragOptions(Area, gaps, TabBarHeight: 28, Scale: 1.5);
        var session = DragSession.Start(space, C, options, out var started)!;
        Assert.Equal(new Rect(504, 8, 488, 484), started.Preview);

        session.PointerMoved(new Point(250, 250), 0);
        var joined = session.Tick(500);
        Assert.Equal(new Rect(8, 8, 984, 484), joined.Preview);

        var drop = session.Finish(600)!;
        Assert.Equal([A, B, C], drop.Leaf.Stack!.Windows);
        Assert.Equal(2, drop.Leaf.Stack.Active);
        Assert.Equal(new Rect(8, 50, 984, 442), drop.Target);
    }

    [Fact]
    public void Preview_off_still_moves_the_layout_and_cancel_puts_the_window_back()
    {
        var (space, root) = Row([400, 600], new Leaf(A), new Leaf(B));
        var session = DragSession.Start(space, A, new DragOptions(Area, NoGaps, DropPreview: false), out var started)!;
        Assert.False(started.PreviewChanged);

        session.PointerMoved(new Point(900, 250), 0);
        var moved = session.Tick(500);
        Assert.True(moved.LayoutChanged);
        Assert.False(moved.PreviewChanged);

        var cancelled = session.Cancel()!;
        Assert.Equal(new Rect(0, 0, 400, 500), cancelled.Slot);
        Assert.Equal([400, 600], ((Group)space.Tree.Root!).Sizes);
        Assert.Equal([A, B], space.Tree.Windows);
    }

    [Fact]
    public void Placeholders_survive_layout_and_audit_during_a_drag()
    {
        var (space, _) = Row([500, 500], new Leaf(A), new Leaf(B));
        Start(space, A);

        var placed = space.Tree.Layout(Area, NoGaps);
        var result = space.Tree.Audit(new HashSet<WindowId> { B });

        Assert.Equal(new Rect(0, 0, 500, 500), placed[0].Rect);
        Assert.Null(placed[0].Leaf.Window);
        Assert.False(result.Changed);
        Assert.Empty(result.Orphans);
        Assert.Equal(2, space.Tree.Root!.Leaves().Count());
    }
}

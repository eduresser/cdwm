using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Manager;
using Cdwm.Core.Settings;
using Cdwm.Core.Tiling;
using Cdwm.Core.Windows;
using static Cdwm.Core.Tests.Manager.ManagerFixture;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Tests.Manager;

public class ManagerLifecycleTests
{
    private static readonly WindowSnapshot A = Window(1);
    private static readonly WindowSnapshot B = Window(2);
    private static readonly WindowSnapshot C = Window(3);

    private static ActionRequested Act(ActionKind kind) => new(new KeyAction(kind));

    [Fact]
    public void A_new_window_reported_focused_before_shown_splits_the_previously_focused_window()
    {
        var world = new ManagerFixture();
        world.Start(A, B);
        world.Focus(A);

        Assert.Empty(world.Focus(C).OfType<PlaceWindow>());
        world.Handle(new WindowShown(C, Desktop1));

        var tree = world.SpaceOf(C).Tree;
        var parent = tree.ParentOf(tree.LeafOf(C.Id)!)!;
        Assert.Equal([tree.LeafOf(A.Id)!, tree.LeafOf(C.Id)!], parent.Children);
        Assert.DoesNotContain(tree.LeafOf(B.Id)!, parent.Children);
        Assert.Equal(C.Id, world.Manager.View.Focused);
        Assert.Equal(C.Id, world.SpaceOf(C).Focus.Windows[0]);
    }

    [Fact]
    public void A_new_window_focused_while_still_invisible_takes_the_focus_when_it_is_shown()
    {
        var world = new ManagerFixture();
        world.Start(A, B);
        world.Focus(A);

        world.Focus(Window(3, style: AppStyle & ~WindowStyles.Visible));
        Assert.Equal(A.Id, world.Manager.View.Focused);
        world.Handle(new WindowShown(C, Desktop1));

        Assert.Equal(C.Id, world.Manager.View.Focused);
        Assert.Equal(C.Id, world.SpaceOf(C).Focus.Windows[0]);
    }

    [Fact]
    public void A_window_focused_before_it_is_shown_does_not_take_the_focus_back_once_another_window_is_focused()
    {
        var world = new ManagerFixture();
        world.Start(A, B);

        world.Focus(Window(3, style: AppStyle & ~WindowStyles.Visible));
        world.Focus(B);
        world.Handle(new WindowShown(C, Desktop1));

        Assert.Equal(B.Id, world.Manager.View.Focused);
    }

    [Fact]
    public void A_suspended_store_app_without_a_desktop_leaves_no_hole_until_it_is_shown()
    {
        var world = new ManagerFixture();
        var suspended = Window(9, frame: new Rect(8, 8, 600, 700), cls: "ApplicationFrameWindow", cloak: CloakState.Shell);
        var desktops = new Dictionary<WindowId, Guid> { [A.Id] = Desktop1 };

        var places = Places(world.Start([suspended, A], A.Id, desktops));

        Assert.Equal(Ids(A), world.Space(Desktop1).Tree.Windows);
        Assert.Equal(new Rect(8, 8, 1904, 1024), places[A.Id].VisibleFrame);
        Assert.False(world.Manager.IsTracked(suspended.Id));

        world.Handle(new CloakChanged(Window(9, frame: new Rect(8, 8, 600, 700), cls: "ApplicationFrameWindow"), Desktop1));

        Assert.Equal(Ids(A, suspended), world.Space(Desktop1).Tree.Windows);
    }

    [Fact]
    public void A_window_sent_to_another_desktop_is_inserted_there_and_stays_tracked()
    {
        var world = new ManagerFixture();
        world.Start(A, B);

        var commands = world.Handle(new CloakChanged(Window(1, cloak: CloakState.Shell), Desktop2));

        Assert.Equal(Ids(B), world.Space(Desktop1).Tree.Windows);
        Assert.Same(world.Space(Desktop1).Tree.LeafOf(B.Id), world.Space(Desktop1).Tree.Root);
        Assert.Equal(Ids(A), world.Space(Desktop2).Tree.Windows);
        Assert.True(world.Manager.IsTracked(A.Id));
        Assert.Equal(WindowState.Tiled, world.Manager.View.StateOf(A.Id));
        Assert.True(world.Manager.View.IsDirty(Key(Desktop2)));
        Assert.Equal([B.Id], commands.OfType<PlaceWindow>().Select(p => p.Window));
    }

    [Fact]
    public void Every_desktop_switch_shell_cloak_without_a_new_desktop_keeps_the_window_in_place()
    {
        var world = new ManagerFixture();
        world.Start(A, B);

        world.Handle(new CloakChanged(Window(1, cloak: CloakState.Shell), null));

        Assert.Equal(Ids(A, B), world.Space(Desktop1).Tree.Windows);
    }

    [Fact]
    public void A_maximized_window_leaves_the_tree_and_returns_next_to_the_same_window_when_restored()
    {
        var world = new ManagerFixture(CoreSettings.Defaults with { GapInner = 0, ActiveHint = false });
        world.Start(A, B, C);
        var tree = world.SpaceOf(A).Tree;
        var rootBefore = (Group)tree.Root!;
        Assert.Same(tree.LeafOf(A.Id), rootBefore.Children[0]);

        var maximized = world.Handle(new MaximizeChanged(Window(2, maximized: true)));

        Assert.Equal(WindowState.Maximized, world.Manager.View.StateOf(B.Id));
        Assert.Equal(Ids(A, C), tree.Windows);
        var places = Places(maximized);
        Assert.Equal(new Rect(960, 0, 960, 1040), places[C.Id].VisibleFrame);
        Assert.DoesNotContain(B.Id, places.Keys);

        var restored = world.Handle(new MaximizeChanged(B));

        Assert.Equal(WindowState.Tiled, world.Manager.View.StateOf(B.Id));
        Assert.Equal(Ids(A, B, C), tree.Windows);
        var root = (Group)tree.Root!;
        Assert.Same(tree.LeafOf(A.Id), root.Children[0]);
        Assert.Equal([tree.LeafOf(B.Id)!, tree.LeafOf(C.Id)!], ((Group)root.Children[1]).Children);
        Assert.Equal(new Rect(960, 0, 960, 520), Places(restored)[B.Id].VisibleFrame);
    }

    [Fact]
    public void Popups_and_own_windows_taking_the_foreground_keep_the_selection()
    {
        var world = new ManagerFixture();
        world.Start(A, B);
        world.Focus(A);
        world.Handle(Act(ActionKind.FocusOut));
        var selected = world.SpaceOf(A).Selection;
        Assert.IsType<Group>(selected);

        var menu = Window(50, cls: "#32768", style: WindowStyles.Visible | WindowStyles.Popup, owner: A.Id);
        var tooltip = Window(51, style: WindowStyles.Visible | WindowStyles.Popup, exStyle: WindowExStyles.ToolWindow);
        var panel = Window(52, process: "cdwm.exe", own: true);
        world.Handle(new WindowShown(tooltip, Desktop1));

        foreach (var popup in new[] { menu, tooltip, panel })
            Assert.Empty(world.Focus(popup));

        Assert.Same(selected, world.SpaceOf(A).Selection);
        Assert.Equal(A.Id, world.Manager.View.Focused);
    }

    [Fact]
    public void Tiling_off_floats_windows_where_they_were_and_on_tiles_them_again_with_the_latest_focused()
    {
        var world = new ManagerFixture();
        world.Start(A, B, C);
        world.Focus(B);
        world.Handle(Act(ActionKind.ToggleFloating));
        var remembered = new Rect(300, 200, 700, 500);
        world.Time.Advance(TimeSpan.FromSeconds(1));
        world.Handle(new LocationChanged(B.Id, remembered));
        world.Handle(Act(ActionKind.ToggleFloating));
        Assert.Equal(WindowState.Tiled, world.Manager.View.StateOf(B.Id));
        world.Focus(C);

        var off = world.Handle(Act(ActionKind.ToggleTiling));

        var space = world.Space(Desktop1);
        Assert.False(space.TilingEnabled);
        Assert.Null(space.Tree.Root);
        Assert.Equal([B.Id], Places(off).Keys);
        Assert.Equal(remembered, Places(off)[B.Id].VisibleFrame);
        Assert.All(Ids(A, B, C), w => Assert.Equal(WindowState.Floating, world.Manager.View.StateOf(w)));
        var saved = Assert.Single(off.OfType<PersistSettings>()).Settings;
        Assert.False(saved.SpaceTiling[Key(Desktop1).ToSettingsKey()]);
        Assert.Contains(new SetTrayState(false, TrayDegradations.None), off);

        var on = world.Handle(new TilingToggleRequested());

        Assert.True(space.TilingEnabled);
        Assert.Equal(3, space.Tree.Windows.Count());
        Assert.Equal(C.Id, world.Manager.View.Focused);
        Assert.Equal(C.Id, space.Focus.Windows[0]);
        Assert.Empty(Assert.Single(on.OfType<PersistSettings>()).Settings.SpaceTiling);
    }

    [Fact]
    public void A_work_area_change_places_every_window_of_the_visible_space_inside_the_new_area()
    {
        var world = new ManagerFixture();
        world.Start(A, B);
        var shrunk = Primary with { WorkArea = new Rect(0, 0, 1920, 980) };

        var commands = world.Handle(new MonitorsChanged([shrunk]));

        var places = Places(commands);
        Assert.Equal([A.Id, B.Id], places.Keys.OrderBy(k => k.Value));
        Assert.All(places.Values, p => Assert.True(shrunk.WorkArea.Contains(p.VisibleFrame), $"{p.VisibleFrame}"));
        Assert.Equal(980 - 8, places[A.Id].VisibleFrame.Bottom);
    }

    [Fact]
    public void Events_about_an_unknown_window_return_nothing()
    {
        var world = new ManagerFixture();
        world.Start();
        var z = Window(99);

        CoreEvent[] events =
        [
            new WindowHidden(z.Id), new WindowDestroyed(z.Id), new MinimizeStarted(z.Id),
            new MaximizeChanged(Window(99, maximized: true)), new LocationChanged(z.Id, new Rect(1, 2, 3, 4)),
            new MoveSizeStarted(z.Id), new DragMoved(z.Id, new Point(5, 5)), new MoveSizeEnded(z.Id),
            new PlacementFailed(z.Id, PlacementError.AccessDenied), new WindowDesktopChanged(z.Id, Desktop2),
        ];

        foreach (var e in events)
            Assert.Empty(world.Handle(e));
        Assert.False(world.Manager.IsTracked(z.Id));
    }

    [Fact]
    public void Activating_a_stacked_window_shows_its_tab_and_restores_a_maximized_window()
    {
        var world = new ManagerFixture();
        var x = A;
        var m = B;
        var y = C;
        world.Start(x, m);
        world.Focus(x);
        world.Handle(Act(ActionKind.ToggleStacking));
        world.Focus(y);
        world.Handle(new WindowShown(y, Desktop1));
        world.Focus(x);
        var stack = world.SpaceOf(x).Tree.LeafOf(x.Id)!.Stack!;
        Assert.Equal(Ids(x, y), stack.Windows);
        Assert.Equal(0, stack.Active);
        world.Handle(new MaximizeChanged(Window(m.Id.Value, maximized: true)));
        Assert.Equal(WindowState.Maximized, world.Manager.View.StateOf(m.Id));

        var commands = world.Focus(y);

        Assert.Equal(1, stack.Active);
        Assert.Equal(WindowState.Tiled, world.Manager.View.StateOf(m.Id));
        Assert.True(Places(commands)[m.Id].RestoreFirst);
        var bars = Assert.Single(commands.OfType<UpdateOverlays>()).Model;
        Assert.Equal(1, Assert.Single(((OverlayScene)bars).Stacks).ActiveIndex);
    }

    [Fact]
    public void Windows_of_a_disconnected_monitor_join_the_remaining_monitor_space_of_the_same_desktop()
    {
        var world = new ManagerFixture();
        var c = Window(3, new Rect(2200, 100, 800, 600));
        var d = Window(4, new Rect(2400, 200, 800, 600));
        world.Start([A, B, c, d], foreground: d.Id, monitors: [Primary, Secondary]);
        Assert.Equal(Ids(c, d), world.Space(Desktop1, Secondary).Tree.Windows);

        var commands = world.Handle(new MonitorsChanged([Primary]));

        var space = world.Space(Desktop1);
        Assert.Equal(4, space.Tree.Windows.Count());
        Assert.All(Ids(A, B, c, d), w => Assert.True(world.Manager.IsTracked(w)));
        Assert.DoesNotContain(Key(Desktop1, Secondary), world.Manager.View.Spaces);
        Assert.Equal(d.Id, space.Focus.Windows[0]);
        Assert.All(Places(commands).Values, p => Assert.True(Primary.WorkArea.Contains(p.VisibleFrame)));
    }

    [Fact]
    public void A_window_whose_placement_is_denied_leaves_the_tree_and_is_never_placed_again()
    {
        var world = new ManagerFixture(CoreSettings.Defaults with { GapInner = 0, ActiveHint = false });
        world.Start(A, B);

        var commands = world.Handle(new PlacementFailed(A.Id, PlacementError.AccessDenied));

        Assert.Equal(WindowState.Unmanaged, world.Manager.View.StateOf(A.Id));
        Assert.Same(world.Space(Desktop1).Tree.LeafOf(B.Id), world.Space(Desktop1).Tree.Root);
        Assert.Equal(new Rect(0, 0, 1920, 1040), Places(commands)[B.Id].VisibleFrame);

        var later = new List<Command>();
        later.AddRange(world.Handle(new WindowShown(A, Desktop1)));
        later.AddRange(world.Focus(A));
        later.AddRange(world.Handle(new MonitorsChanged([Primary with { WorkArea = new Rect(0, 0, 1920, 1000) }])));
        later.AddRange(world.Handle(new WindowShown(C, Desktop1)));
        Assert.DoesNotContain(later.OfType<PlaceWindow>(), p => p.Window == A.Id);
        Assert.Equal(WindowState.Unmanaged, world.Manager.View.StateOf(A.Id));
    }

    [Fact]
    public void Start_up_tiles_existing_windows_bottom_to_top_restoring_the_maximized_one_and_focuses_the_foreground()
    {
        var world = new ManagerFixture();
        var m = Window(9, new Rect(0, 0, 1920, 1040), maximized: true);

        var commands = world.Start([m, A, B, C], foreground: C.Id);

        var space = world.Space(Desktop1);
        Assert.Equal(Ids(m, A, B, C), space.Tree.Windows);
        var places = Places(commands);
        Assert.True(places[m.Id].RestoreFirst);
        Assert.All(Ids(A, B, C), w => Assert.False(places[w].RestoreFirst));
        Assert.Equal(C.Id, world.Manager.View.Focused);
        Assert.Equal(C.Id, space.Focus.Windows[0]);
    }

    [Fact]
    public void After_a_desktop_switch_the_latest_window_of_that_desktop_is_focused_and_an_empty_desktop_gets_none()
    {
        var world = new ManagerFixture();
        var v = Window(5);
        var w = Window(6);
        world.Start(
            [A, v, w],
            foreground: A.Id,
            desktopOf: new Dictionary<WindowId, Guid> { [A.Id] = Desktop1, [v.Id] = Desktop2, [w.Id] = Desktop2 });

        var toTwo = world.Handle(new DesktopsChanged(Layout(1), Caps));

        Assert.Equal(new FocusWindowCommand(w.Id), Assert.Single(toTwo.OfType<FocusWindowCommand>()));
        Assert.Equal([v.Id, w.Id], Places(toTwo).Keys.OrderBy(k => k.Value));

        world.Focus(w);
        var toThree = world.Handle(new DesktopsChanged(Layout(2), Caps));

        Assert.Empty(toThree.OfType<FocusWindowCommand>());
    }

    [Fact]
    public void A_minimized_window_returns_beside_its_remembered_sibling()
    {
        var world = new ManagerFixture();
        world.Start(A, B, C);
        var tree = world.SpaceOf(A).Tree;

        world.Handle(new MinimizeStarted(B.Id));
        Assert.Equal(Ids(A, C), tree.Windows);
        world.Focus(A);
        world.Handle(new MinimizeEnded(B, Desktop1));

        Assert.Equal(Ids(A, B, C), tree.Windows);
        Assert.Equal([tree.LeafOf(B.Id)!, tree.LeafOf(C.Id)!], tree.ParentOf(tree.LeafOf(B.Id)!)!.Children);
    }

    [Fact]
    public void Only_windows_the_manager_would_take_in_may_be_probed_before_they_are_reported()
    {
        var rules = new[] { new ExceptionRule("keep away", WindowDisposition.Ignore, "keepaway.exe", null, null, null) };
        var manager = new WindowManager(
            ManagerOptions.Default, new WindowClassifier(rules, cdwmElevated: true), new FakeTime(), new RecordingLog());

        Assert.True(manager.WouldManage(Window(1)));
        Assert.True(manager.WouldManage(Window(2, cls: "#32770")));
        Assert.False(manager.WouldManage(Window(3, process: "keepaway.exe")));
        Assert.False(manager.WouldManage(Window(4, style: AppStyle & ~WindowStyles.Caption)));
        Assert.False(manager.WouldManage(Window(5, exStyle: WindowExStyles.ToolWindow)));
        Assert.False(manager.Registry.Contains(new WindowId(1)));
    }

    [Fact]
    public void A_new_window_is_probed_once_after_it_is_placed_and_put_back_in_its_slot()
    {
        var world = new ManagerFixture();
        world.Start(A);

        var commands = world.Handle(new WindowShown(B, Desktop1)).ToList();

        var place = commands.OfType<PlaceWindow>().Single(p => p.Window == B.Id);
        var probe = commands.OfType<ProbeMinimum>().Single(p => p.Window == B.Id);
        Assert.True(commands.IndexOf(place) < commands.IndexOf(probe));
        Assert.Equal(place.VisibleFrame, probe.VisibleFrame);

        world.Focus(B);
        var later = world.Handle(new WindowShown(C, Desktop1));
        Assert.Contains(later.OfType<PlaceWindow>(), p => p.Window == B.Id);
        Assert.DoesNotContain(later.OfType<ProbeMinimum>(), p => p.Window == B.Id);
    }

    [Fact]
    public void A_window_whose_minimum_is_already_known_is_not_probed()
    {
        var world = new ManagerFixture();
        world.Start(A);
        var known = B with { DeclaredLimits = new SizeLimits(new Size(500, 0), default) };

        var commands = world.Handle(new WindowShown(known, Desktop1));

        Assert.Contains(commands.OfType<PlaceWindow>(), p => p.Window == B.Id);
        Assert.Empty(commands.OfType<ProbeMinimum>());
    }

    [Fact]
    public void A_minimum_measured_after_the_first_placement_widens_the_slot()
    {
        var world = new ManagerFixture();
        world.Start(A);
        var first = Places(world.Handle(new WindowShown(B, Desktop1)))[B.Id].VisibleFrame;
        Assert.True(first.Width < 1200);

        var places = Places(world.Handle(new MinimumMeasured(B.Id, new SizeLimits(new Size(1200, 0), default))));

        Assert.True(places[B.Id].VisibleFrame.Width >= 1200);
        Assert.True(places[A.Id].VisibleFrame.Width < first.Width);
    }
}

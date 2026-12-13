using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Manager;
using Cdwm.Core.Tests.Manager;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Navigation;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tests.Navigation;

public class MovePlannerTests
{
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);
    private static readonly WindowId X = new(5);
    private static readonly WindowId Y = new(6);

    private static readonly Rect Area = new(0, 0, 1920, 1080);

    private static MoveContext Context(ConstraintStore? minimums = null) =>
        new(Area, new Gaps(0, 0), minimums ?? new ConstraintStore(), 0);

    private static TilingTree TreeOf(Node root)
    {
        var tree = new TilingTree(default, root);
        tree.Layout(Area, new Gaps(0, 0));
        return tree;
    }

    private static Dictionary<WindowId, Rect> Press(TilingTree tree, Leaf node, Direction dir, MovePlan expected)
    {
        var context = Context();
        var plan = MovePlanner.Plan(tree, node, dir, context);
        Assert.Equal(expected, plan);
        Assert.Equal(MoveOutcomeKind.Moved, MovePlanner.Execute(tree, node, dir, plan, context).Kind);
        Clamp.Run(tree, Area, context.Gaps, context.Minimums, 0);
        return tree.Layout(Area, context.Gaps).ToDictionary(p => p.Leaf.ActiveWindow!.Value, p => p.Rect);
    }

    private static TilingTree RowOfThree(out Leaf a) =>
        TreeOf(new Group(Axis.Row, [a = new Leaf(A), new Leaf(B), new Leaf(C)], [640, 640, 640]));

    [Fact]
    public void Passing_a_neighbour_in_a_row_of_three_takes_two_presses()
    {
        var tree = RowOfThree(out var a);

        var first = Press(tree, a, Direction.Right, MovePlan.Steps(1));

        Assert.Equal(new Rect(0, 0, 480, 1080), first[A]);
        Assert.Equal(new Rect(480, 0, 480, 1080), first[B]);
        Assert.Equal(new Rect(960, 0, 960, 1080), first[C]);

        var second = Press(tree, a, Direction.Right, MovePlan.Steps(1));

        Assert.Equal(new Rect(0, 0, 480, 1080), second[B]);
        Assert.Equal(new Rect(480, 0, 480, 1080), second[A]);
        Assert.Equal(new Rect(960, 0, 960, 1080), second[C]);
    }

    [Fact]
    public void Moving_down_out_of_a_row_grows_into_the_row_below()
    {
        var a = new Leaf(A);
        var top = new Group(Axis.Row, [a, new Leaf(B)], [960, 960]);
        var tree = TreeOf(new Group(Axis.Column, [top, new Leaf(C)], [540, 540]));

        var rects = Press(tree, a, Direction.Down, MovePlan.Grow);

        Assert.Equal(new Rect(0, 0, 960, 1080), rects[A]);
        Assert.Equal(new Rect(960, 0, 960, 540), rects[B]);
        Assert.Equal(new Rect(960, 540, 960, 540), rects[C]);
    }

    [Fact]
    public void At_the_strip_edge_the_window_first_takes_half_then_leaves()
    {
        var tree = RowOfThree(out var a);

        var rects = Press(tree, a, Direction.Left, MovePlan.StepsThenHalf(0));

        Assert.Equal(new Rect(0, 0, 960, 1080), rects[A]);
        Assert.Equal(new Rect(960, 0, 480, 1080), rects[B]);
        Assert.Equal(new Rect(1440, 0, 480, 1080), rects[C]);

        var plan = MovePlanner.Plan(tree, a, Direction.Left, Context());
        Assert.Equal(MovePlan.StepsThenLeave(0), plan);
        Assert.Equal(MoveOutcome.Leave, MovePlanner.Execute(tree, a, Direction.Left, plan, Context()));
    }

    [Fact]
    public void Steps_that_cannot_fit_are_skipped_and_only_sideways_moves_leave()
    {
        var minimums = new ConstraintStore();
        minimums.SetDeclared(X, new Size(800, 600), default);
        minimums.SetDeclared(Y, new Size(800, 120), default);
        minimums.SetDeclared(A, new Size(800, 600), default);
        var a = new Leaf(A);
        var column = new Group(Axis.Column, [new Leaf(Y), a], [540, 540]);
        var tree = TreeOf(new Group(Axis.Row, [new Leaf(X), column], [960, 960]));
        var context = Context(minimums);

        var left = MovePlanner.Plan(tree, a, Direction.Left, context);

        Assert.Equal(MovePlanKind.StepsThenLeave, left.Kind);
        Assert.True(left.Count > 0);
        Assert.Equal(MoveOutcome.Leave, MovePlanner.Execute(tree, a, Direction.Left, left, context));
        Assert.Same(column, tree.ParentOf(a));
        Assert.Equal(MovePlan.Nothing, MovePlanner.Plan(tree, a, Direction.Down, context));
    }

    [Fact]
    public void The_window_manager_moves_within_the_layout_then_sends_the_window_to_the_previous_workspace()
    {
        var world = new ManagerFixture();
        var left = ManagerFixture.Window(1);
        var right = ManagerFixture.Window(2);
        world.Start(left, right);
        world.Focus(left);
        var move = (Direction dir) => world.Handle(new ActionRequested(new KeyAction(ActionKind.Move, dir)));

        var swapped = ManagerFixture.Places(move(Direction.Right));

        Assert.True(swapped[left.Id].VisibleFrame.X > swapped[right.Id].VisibleFrame.X);
        var back = move(Direction.Left);
        Assert.Empty(back.OfType<RunDesktopPlan>());
        var placed = ManagerFixture.Places(back);
        Assert.True(placed[left.Id].VisibleFrame.X < placed[right.Id].VisibleFrame.X);

        var leaving = move(Direction.Left);
        var plan = Assert.Single(leaving.OfType<RunDesktopPlan>()).Plan;
        Assert.Contains(plan.Ops, op => op is Cdwm.Core.Workspaces.MoveWindowToDesktop m && m.Window == left.Id);
        Assert.Equal(right.Id, Assert.Single(leaving.OfType<PlaceWindow>()).Window);
    }

    [Fact]
    public void A_maximized_tiled_window_is_restored_into_its_slot_and_then_moved()
    {
        var world = new ManagerFixture(Cdwm.Core.Settings.Settings.Defaults with { GapInner = 0, ActiveHint = false });
        var left = ManagerFixture.Window(1);
        var right = ManagerFixture.Window(2);
        world.Start(left, right);
        world.Handle(new MaximizeChanged(ManagerFixture.Window(1, maximized: true)));
        world.Focus(ManagerFixture.Window(1, maximized: true));

        var moved = world.Handle(new ActionRequested(new KeyAction(ActionKind.Move, Direction.Right)));

        Assert.False(world.SpaceOf(left).IsMaximized(left.Id));
        var places = ManagerFixture.Places(moved);
        Assert.Equal(new PlaceWindow(left.Id, new Rect(960, 0, 960, 1040), true), places[left.Id]);
        Assert.Equal(new Rect(0, 0, 960, 1040), places[right.Id].VisibleFrame);
    }
}

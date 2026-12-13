using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Manager;
using Cdwm.Core.Tests.Manager;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Navigation;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Tests.Navigation;

public class StackTabsTests
{
    private static readonly WindowId A = new(1);
    private static readonly WindowId S1 = new(11);
    private static readonly WindowId S2 = new(12);
    private static readonly WindowId S3 = new(13);

    [Theory]
    [InlineData(2, 1, 0)]
    [InlineData(0, -1, 2)]
    [InlineData(1, 1, 2)]
    public void Cycling_tabs_wraps_around_the_stack(int active, int step, int expected)
    {
        var stack = new Leaf(new Stack([S1, S2, S3], active));

        var shown = StackTabs.Cycle(stack, step);

        Assert.Equal(expected, stack.Stack!.Active);
        Assert.Equal(stack.Stack.Windows[expected], shown);
        Assert.Equal([S1, S2, S3], stack.Stack.Windows);
    }

    [Fact]
    public void Cycling_a_stack_of_one_or_a_plain_window_does_nothing()
    {
        var single = new Leaf(new Stack([S1]));

        Assert.Null(StackTabs.Cycle(single, 1));
        Assert.Equal(0, single.Stack!.Active);
        Assert.Null(StackTabs.Cycle(new Leaf(A), 1));
    }

    [Fact]
    public void The_first_tab_moved_left_leaves_the_stack_and_takes_the_left_half_of_its_slot()
    {
        var area = new Rect(0, 0, 1920, 1080);
        var stack = new Leaf(new Stack([S1, S2, S3], active: 0));
        var tree = new TilingTree(default, stack);
        tree.Layout(area, new Gaps(0, 0));

        var result = StackTabs.MoveTab(tree, stack, Direction.Left);

        Assert.Equal(MoveStepResult.ShiftFocus(S1), result);
        Assert.Equal([S2, S3], stack.Stack!.Windows);
        var rects = tree.Layout(area, new Gaps(0, 0)).ToDictionary(p => p.Leaf.ActiveWindow!.Value, p => p.Rect);
        Assert.Equal(new Rect(0, 0, 960, 1080), rects[S1]);
        Assert.Equal(new Rect(960, 0, 960, 1080), rects[S2]);
        var root = Assert.IsType<Group>(tree.Root);
        Assert.Equal(Axis.Row, root.Axis);
    }

    [Fact]
    public void A_middle_tab_moved_left_reorders_once_and_stays_active()
    {
        var stack = new Leaf(new Stack([S1, S2, S3], active: 1));
        var tree = new TilingTree(default, stack);

        Assert.Equal(MoveStepResult.Done, StackTabs.MoveTab(tree, stack, Direction.Left));

        Assert.Same(stack, tree.Root);
        Assert.Equal([S2, S1, S3], stack.Stack!.Windows);
        Assert.Equal(0, stack.Stack.Active);
    }

    [Fact]
    public void Window_manager_cycles_tabs_with_wrap_and_takes_the_first_tab_out_to_the_left()
    {
        var world = new ManagerFixture(CoreSettings.Defaults with { GapInner = 0, ActiveHint = false });
        var x = ManagerFixture.Window(1);
        var y = ManagerFixture.Window(2);
        world.Start(x);
        world.Focus(x);
        world.Handle(new ActionRequested(new KeyAction(ActionKind.ToggleStacking)));
        world.Focus(y);
        world.Handle(new WindowShown(y, ManagerFixture.Desktop1));
        var stack = world.SpaceOf(x).Tree.LeafOf(x.Id)!.Stack!;
        Assert.Equal([x.Id, y.Id], stack.Windows);
        Assert.Equal(1, stack.Active);

        var cycled = world.Handle(new ActionRequested(new KeyAction(ActionKind.NextTab)));
        Assert.Equal(0, stack.Active);
        Assert.Equal(new FocusWindowCommand(x.Id), Assert.Single(cycled.OfType<FocusWindowCommand>()));
        world.Focus(x);

        var moved = world.Handle(new ActionRequested(new KeyAction(ActionKind.Move, Direction.Left)));

        Assert.Equal(new FocusWindowCommand(x.Id), Assert.Single(moved.OfType<FocusWindowCommand>()));
        Assert.False(world.SpaceOf(x).Tree.LeafOf(x.Id)!.IsStack);
        Assert.Equal([y.Id], stack.Windows);
        Assert.Equal(new Rect(0, 0, 960, 1040), ManagerFixture.Places(moved)[x.Id].VisibleFrame);
    }
}

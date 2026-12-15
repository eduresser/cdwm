using Cdwm.Core.Input;
using Cdwm.Core.Manager;
using Cdwm.Core.Windows;
using static Cdwm.Core.Tests.Manager.ManagerFixture;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Tests.Manager;

public class ManagerActivationTests
{
    private static readonly WindowSnapshot A = Window(1);
    private static readonly WindowSnapshot B = Window(2);

    private static ManagerFixture World() => new(CoreSettings.Defaults with { GapInner = 0, ActiveHint = false });

    [Fact]
    public void A_window_opened_by_a_launch_shortcut_is_activated_when_it_arrives()
    {
        var world = World();
        world.Start(A);
        world.Handle(new ActionRequested(new KeyAction(ActionKind.LaunchTerminal)));

        var commands = world.Handle(new WindowShown(B, Desktop1));

        Assert.Contains(new FocusWindowCommand(B.Id), commands);
    }

    [Fact]
    public void A_window_opened_long_after_a_launch_is_left_alone()
    {
        var world = World();
        world.Start(A);
        world.Handle(new ActionRequested(new KeyAction(ActionKind.LaunchTerminal)));
        world.Time.Advance(TimeSpan.FromSeconds(30));

        var commands = world.Handle(new WindowShown(B, Desktop1));

        Assert.DoesNotContain(commands, c => c is FocusWindowCommand);
    }

    [Fact]
    public void A_new_window_reported_active_before_it_is_shown_is_activated_for_real()
    {
        var world = World();
        world.Start(A);
        world.Handle(new ForegroundChanged(B));

        var commands = world.Handle(new WindowShown(B, Desktop1));

        Assert.Contains(new FocusWindowCommand(B.Id), commands);
    }

    [Fact]
    public void The_outline_moves_to_the_window_that_really_has_the_foreground()
    {
        var world = World();
        world.Start(A, B);
        world.Focus(B);
        Assert.Equal(B.Id, world.Manager.View.Focused);

        world.Handle(new ReconcileSnapshot(
            [A, B], new Dictionary<Cdwm.Core.Geometry.WindowId, Guid> { [A.Id] = Desktop1, [B.Id] = Desktop1 },
            LeftButtonDown: false, Foreground: A.Id));

        Assert.Equal(A.Id, world.Manager.View.Focused);
    }
}

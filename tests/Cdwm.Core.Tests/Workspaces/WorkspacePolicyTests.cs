using Cdwm.Core.Geometry;
using Cdwm.Core.Windows;
using Cdwm.Core.Workspaces;

namespace Cdwm.Core.Tests.Workspaces;

public class WorkspacePolicyTests
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(600);
    private static readonly DesktopCapabilities Win11 = new(true, CanReorder: true, AnimatedSwitch: true, null);
    private static readonly DesktopCapabilities Win10 = new(true, CanReorder: false, AnimatedSwitch: false, null);

    private static readonly Guid D1 = Guid.Parse("0a6c1f00-0000-4000-8000-000000000001");
    private static readonly Guid D2 = Guid.Parse("0a6c1f00-0000-4000-8000-000000000002");
    private static readonly Guid D3 = Guid.Parse("0a6c1f00-0000-4000-8000-000000000003");
    private static readonly Guid D4 = Guid.Parse("0a6c1f00-0000-4000-8000-000000000004");
    private static readonly Guid D5 = Guid.Parse("0a6c1f00-0000-4000-8000-000000000005");

    private static readonly WindowId Editor = new(0x10A2);
    private static readonly WindowId Terminal = new(0x20B4);

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private static DesktopLayout Layout(int current, params Guid[] ids) =>
        new(ids.Select(id => new DesktopInfo(id, null)).ToArray(), current);

    private static HashSet<Guid> Occupied(params Guid[] ids) => new(ids);

    private static (WorkspacePolicy Policy, ManualClock Clock) SettledOn(DesktopLayout layout)
    {
        var clock = new ManualClock();
        var policy = new WorkspacePolicy(clock, Settle);
        policy.ObserveLayout(layout);
        return (policy, clock);
    }

    [Fact]
    public void Leaving_an_empty_workspace_removes_it_after_the_switch_settles()
    {
        var (policy, clock) = SettledOn(Layout(1, D1, D2, D3));
        var occupied = Occupied(D1, D3);

        var onThird = Layout(2, D1, D2, D3);
        policy.ObserveLayout(onThird);
        clock.Advance(TimeSpan.FromMilliseconds(599));
        Assert.True(policy.Cleanup(onThird, occupied, Win11).IsEmpty);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        var plan = policy.Cleanup(onThird, occupied, Win11);

        Assert.Equal(new DesktopOp[] { new RemoveDesktop(D2, D3) }, plan.Ops);
    }

    [Fact]
    public void A_vertical_swipe_removes_the_workspace_made_ready_for_a_horizontal_one_without_waiting()
    {
        var layout = Layout(1, D1, D2);
        var (policy, _) = SettledOn(layout);

        Assert.Equal(new DesktopOp[] { new CreateDesktop(2) }, policy.PrepareSwipe(layout, Occupied(D2), Win11).Ops);
        var made = Layout(1, D1, D2, D3);
        Assert.True(policy.Cleanup(made, Occupied(D2), Win11).IsEmpty);

        var plan = policy.CleanupNow(made, Occupied(D2), Win11);

        Assert.Equal(new DesktopOp[] { new RemoveDesktop(D3, D2), new RemoveDesktop(D1, D2) }, plan.Ops);
    }

    [Fact]
    public void Cleanup_keeps_the_empty_workspace_on_screen_and_removes_the_other()
    {
        var layout = Layout(0, D1, D2);
        var (policy, _) = SettledOn(layout);

        var plan = policy.Cleanup(layout, Occupied(), Win10);

        Assert.Equal(new DesktopOp[] { new RemoveDesktop(D2, D1) }, plan.Ops);
    }

    [Fact]
    public void Minimized_windows_occupy_their_workspace_and_ignored_windows_do_not()
    {
        var occupied = WorkspaceOccupancy.From(new[]
        {
            (D1, WindowDisposition.Tile, true),
            (D2, WindowDisposition.Ignore, false),
            (D2, WindowDisposition.Ignore, true),
            (D3, WindowDisposition.Float, false),
        });

        Assert.Equal(new[] { D1, D3 }, occupied.Order());
    }

    [Fact]
    public void Switching_back_mid_slide_removes_nothing_and_keeps_the_workspace_returned_to()
    {
        var (policy, clock) = SettledOn(Layout(1, D1, D2, D3));
        var occupied = Occupied(D1, D3);

        var left = Layout(2, D1, D2, D3);
        policy.ObserveLayout(left);
        Assert.True(policy.Cleanup(left, occupied, Win11).IsEmpty);

        clock.Advance(TimeSpan.FromMilliseconds(200));
        var back = Layout(1, D1, D2, D3);
        policy.ObserveLayout(back);
        Assert.True(policy.Cleanup(back, occupied, Win11).IsEmpty);

        clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.False(policy.IsSettled);
        Assert.True(policy.Cleanup(back, occupied, Win11).IsEmpty);

        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.True(policy.IsSettled);
        Assert.True(policy.Cleanup(back, occupied, Win11).IsEmpty);
    }

    [Fact]
    public void A_renamed_empty_workspace_is_never_removed()
    {
        var layout = new DesktopLayout(new[] { new DesktopInfo(D1, null), new DesktopInfo(D2, "Music") }, 0);
        var (policy, _) = SettledOn(layout);

        Assert.True(policy.Cleanup(layout, Occupied(D1), Win11).IsEmpty);
    }

    [Fact]
    public void Next_from_an_occupied_last_workspace_creates_one_at_the_end_and_switches_to_it()
    {
        var layout = Layout(1, D1, D2);
        var (policy, _) = SettledOn(layout);

        var plan = policy.Next(layout, Occupied(D1, D2), Win11);

        Assert.Equal(new DesktopOp[] { new CreateDesktop(2), new SwitchDesktop(new DesktopRef.Created()) }, plan.Ops);
    }

    [Fact]
    public void Next_from_an_empty_last_workspace_does_nothing_and_does_not_wrap()
    {
        var layout = Layout(1, D1, D2);
        var (policy, _) = SettledOn(layout);

        Assert.True(policy.Next(layout, Occupied(D1), Win11).IsEmpty);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Previous_from_the_first_workspace_creates_at_the_start_only_when_desktops_can_be_reordered(bool canReorder)
    {
        var layout = Layout(0, D1, D2);
        var (policy, _) = SettledOn(layout);
        var caps = canReorder ? Win11 : Win10;

        var plan = policy.Previous(layout, Occupied(D1, D2), caps);

        if (canReorder)
            Assert.Equal(new DesktopOp[] { new CreateDesktop(0), new SwitchDesktop(new DesktopRef.Created()) }, plan.Ops);
        else
            Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void Moving_the_only_window_past_the_end_is_refused()
    {
        var layout = Layout(1, D1, D2);
        var (policy, _) = SettledOn(layout);

        Assert.True(policy.MoveWindowNext(Editor, aloneOnCurrent: true, layout, Occupied(D1, D2), Win11).IsEmpty);
    }

    [Fact]
    public void Moving_a_window_with_company_past_the_end_creates_a_workspace_and_follows_with_focus()
    {
        var layout = Layout(1, D1, D2);
        var (policy, _) = SettledOn(layout);

        var plan = policy.MoveWindowNext(Terminal, aloneOnCurrent: false, layout, Occupied(D1, D2), Win10);

        var created = new DesktopRef.Created();
        Assert.Equal(
            new DesktopOp[]
            {
                new CreateDesktop(2),
                new MoveWindowToDesktop(Terminal, created),
                new SwitchDesktop(created),
                new FocusWindow(Terminal),
            },
            plan.Ops);
    }

    [Fact]
    public void Workspace_numbers_ignore_the_current_and_missing_ones_and_zero_goes_to_an_empty_last()
    {
        var layout = Layout(1, D1, D2, D3, D4);
        var (policy, _) = SettledOn(layout);
        var occupied = Occupied(D1, D2, D3);

        Assert.True(policy.GoTo(2, layout, occupied, Win11).IsEmpty);
        Assert.True(policy.GoTo(7, layout, occupied, Win11).IsEmpty);
        Assert.Equal(
            new DesktopOp[] { new SwitchDesktop(new DesktopRef.Existing(D4)) },
            policy.GoToLast(layout, occupied, Win11).Ops);
    }

    [Fact]
    public void Zero_creates_an_empty_workspace_after_an_occupied_last_and_switches_to_it()
    {
        var layout = Layout(1, D1, D2, D3, D4);
        var (policy, _) = SettledOn(layout);
        var occupied = Occupied(D1, D2, D4);

        var plan = policy.GoToLast(layout, occupied, Win10);

        Assert.Equal(
            new DesktopOp[]
            {
                new RemoveDesktop(D3, D2),
                new CreateDesktop(3),
                new SwitchDesktop(new DesktopRef.Created()),
            },
            plan.Ops);
    }

    [Fact]
    public void Moving_to_the_last_workspace_creates_one_after_an_occupied_last_unless_the_window_is_alone_there()
    {
        var onLast = Layout(1, D1, D2);
        var (policy, _) = SettledOn(onLast);
        var occupied = Occupied(D1, D2);

        Assert.True(policy.MoveWindowToLast(Editor, aloneOnCurrent: true, onLast, occupied, Win11).IsEmpty);

        var created = new DesktopRef.Created();
        Assert.Equal(
            new DesktopOp[]
            {
                new CreateDesktop(2),
                new MoveWindowToDesktop(Terminal, created),
                new SwitchDesktop(created),
                new FocusWindow(Terminal),
            },
            policy.MoveWindowToLast(Terminal, aloneOnCurrent: false, onLast, occupied, Win11).Ops);
    }

    [Fact]
    public void Cleanup_before_a_numbered_switch_keeps_the_target_and_switches_by_identity()
    {
        var layout = Layout(0, D1, D2, D3, D4, D5);
        var (policy, _) = SettledOn(layout);

        var plan = policy.GoTo(4, layout, Occupied(D1, D2, D5), Win11);

        Assert.Equal(
            new DesktopOp[] { new RemoveDesktop(D3, D1), new SwitchDesktop(new DesktopRef.Existing(D4)) },
            plan.Ops);
    }

    [Fact]
    public void A_second_key_press_before_the_first_switch_is_observed_removes_nothing()
    {
        var layout = Layout(0, D1, D2, D3, D4, D5);
        var (policy, clock) = SettledOn(layout);
        var occupied = Occupied(D1, D5);

        policy.GoTo(4, layout, occupied, Win11);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        var second = policy.GoTo(3, layout, occupied, Win11);

        Assert.Equal(new DesktopOp[] { new SwitchDesktop(new DesktopRef.Existing(D3)) }, second.Ops);
    }

    [Fact]
    public void Without_a_backend_every_plan_is_empty_and_the_reason_is_kept()
    {
        var layout = Layout(1, D1, D2, D3);
        var (policy, _) = SettledOn(layout);
        var occupied = Occupied(D2);
        var down = DesktopCapabilities.Unavailable("Windows build 22631 is not supported");

        var plans = new[]
        {
            policy.Next(layout, occupied, down),
            policy.Previous(layout, occupied, down),
            policy.GoTo(1, layout, occupied, down),
            policy.GoToLast(layout, occupied, down),
            policy.MoveWindowNext(Editor, false, layout, occupied, down),
            policy.MoveWindowPrevious(Editor, false, layout, occupied, down),
            policy.MoveWindowTo(3, Editor, layout, occupied, down),
            policy.MoveWindowToLast(Editor, false, layout, occupied, down),
            policy.Cleanup(layout, occupied, down),
        };

        Assert.All(plans, p => Assert.True(p.IsEmpty));
        Assert.Equal("Windows build 22631 is not supported", down.UnavailableReason);
    }
}

using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;

namespace Cdwm.Core.Tests.Manager;

public class TimerScheduleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);
    private static readonly WindowId Window = new(0x3C1E);
    private static readonly WindowId Terminal = new(0x20B4);
    private static readonly TimerKey Reconcile = new(TimerKind.Reconcile);

    [Fact]
    public void Drift_request_keeps_an_earlier_pending_reconcile_and_pulls_a_later_one_forward()
    {
        var schedule = new TimerSchedule();
        schedule.Arm(Reconcile, T0.AddMilliseconds(50));
        schedule.ArmNoLaterThan(Reconcile, T0.AddMilliseconds(120));
        Assert.Equal(T0.AddMilliseconds(50), schedule.DueOf(Reconcile));

        schedule.Arm(Reconcile, T0.AddMilliseconds(1500));
        schedule.ArmNoLaterThan(Reconcile, T0.AddMilliseconds(120));
        Assert.Equal(T0.AddMilliseconds(120), schedule.DueOf(Reconcile));
        Assert.Equal(T0.AddMilliseconds(120), schedule.NextDue);
    }

    [Fact]
    public void TakeDue_returns_only_expired_timers_in_due_order_and_leaves_the_rest()
    {
        var schedule = new TimerSchedule();
        var firstPlacement = new TimerKey(TimerKind.FirstPlacementCheck, Window);
        var dpi = new TimerKey(TimerKind.DpiReplace, Terminal);
        var settle = new TimerKey(TimerKind.DesktopSettle);
        schedule.Arm(Reconcile, T0.AddMilliseconds(1500));
        schedule.Arm(firstPlacement, T0.AddMilliseconds(400));
        schedule.Arm(dpi, T0.AddMilliseconds(100));
        schedule.Arm(settle, T0.AddMilliseconds(400));

        var due = schedule.TakeDue(T0.AddMilliseconds(400));

        Assert.Equal([dpi, firstPlacement, settle], due);
        Assert.Equal(1, schedule.Count);
        Assert.Equal(T0.AddMilliseconds(1500), schedule.NextDue);
        Assert.Empty(schedule.TakeDue(T0.AddMilliseconds(400)));
    }

    [Fact]
    public void Rearming_replaces_the_due_time_and_cancelling_a_window_drops_only_its_timers()
    {
        var schedule = new TimerSchedule();
        schedule.Arm(new TimerKey(TimerKind.FirstPlacementCheck, Window), T0.AddMilliseconds(400));
        schedule.Arm(new TimerKey(TimerKind.FirstPlacementCheck, Window), T0.AddMilliseconds(900));
        schedule.Arm(new TimerKey(TimerKind.DpiReplace, Window), T0.AddMilliseconds(100));
        schedule.Arm(new TimerKey(TimerKind.DpiReplace, Terminal), T0.AddMilliseconds(100));
        schedule.Arm(Reconcile, T0.AddMilliseconds(1500));

        Assert.Empty(schedule.TakeDue(T0.AddMilliseconds(99)));
        Assert.Equal(T0.AddMilliseconds(900), schedule.DueOf(new TimerKey(TimerKind.FirstPlacementCheck, Window)));

        schedule.CancelWindow(Window);

        Assert.Equal(2, schedule.Count);
        Assert.True(schedule.IsArmed(new TimerKey(TimerKind.DpiReplace, Terminal)));
        Assert.True(schedule.IsArmed(Reconcile));
        Assert.Null(new TimerSchedule().NextDue);
    }
}

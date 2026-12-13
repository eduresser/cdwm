using Cdwm.Core.Workspaces;

namespace Cdwm.Core.Tests.Workspaces;

public class TaskbarFilterTests
{
    [Fact]
    public void Start_with_only_current_desktop_remembers_1_and_writes_0()
    {
        var plan = TaskbarFilter.OnStart(wanted: true, current: 1, remembered: null);

        Assert.Equal(new TaskbarFilterPlan(new(1), new(0), false), plan);
    }

    [Fact]
    public void Start_with_missing_value_remembers_missing_and_writes_0()
    {
        var plan = TaskbarFilter.OnStart(wanted: true, current: null, remembered: null);

        Assert.Equal(new TaskbarFilterPlan(new(null), new(0), false), plan);
    }

    [Fact]
    public void Start_with_value_already_0_does_nothing()
    {
        Assert.Equal(TaskbarFilterPlan.None, TaskbarFilter.OnStart(wanted: true, current: 0, remembered: null));
    }

    [Fact]
    public void Start_after_a_crash_keeps_the_remembered_value()
    {
        Assert.Equal(TaskbarFilterPlan.None, TaskbarFilter.OnStart(wanted: true, current: 0, remembered: new(1)));
    }

    [Fact]
    public void Start_with_setting_off_restores_a_value_left_by_a_crash()
    {
        var plan = TaskbarFilter.OnStart(wanted: false, current: 0, remembered: new(null));

        Assert.Equal(new TaskbarFilterPlan(null, new(null), true), plan);
    }

    [Fact]
    public void Stop_restores_1_and_forgets_it()
    {
        var plan = TaskbarFilter.OnStop(current: 0, remembered: new(1));

        Assert.Equal(new TaskbarFilterPlan(null, new(1), true), plan);
    }

    [Fact]
    public void Stop_deletes_the_value_when_it_was_missing()
    {
        var plan = TaskbarFilter.OnStop(current: 0, remembered: new(null));

        Assert.Equal(new TaskbarFilterPlan(null, new(null), true), plan);
    }

    [Fact]
    public void Stop_after_the_user_changed_the_option_only_forgets()
    {
        var plan = TaskbarFilter.OnStop(current: 1, remembered: new(null));

        Assert.Equal(new TaskbarFilterPlan(null, null, true), plan);
    }
}

namespace Cdwm.Core.Workspaces;

// Value null means the registry value is missing, which Windows reads as "only the desktop in use".
public sealed record TaskbarFilterValue(int? Value);

// The platform runs the steps in order: save Remember, then apply Set (delete when its Value is null) and reload
// Explorer, then Forget once Set succeeded. Remember is saved first so a crash mid-change never loses the user's value.
public sealed record TaskbarFilterPlan(TaskbarFilterValue? Remember, TaskbarFilterValue? Set, bool Forget)
{
    public static TaskbarFilterPlan None { get; } = new(null, null, false);
}

public static class TaskbarFilter
{
    public const int AllDesktops = 0;

    public static TaskbarFilterPlan OnStart(bool wanted, int? current, TaskbarFilterValue? remembered)
    {
        if (!wanted)
            return OnStop(current, remembered);

        if (current == AllDesktops)
            return TaskbarFilterPlan.None;

        // A value remembered by a run that crashed is the user's real choice; the current one may be ours or Windows'.
        return new(remembered is null ? new TaskbarFilterValue(current) : null, new TaskbarFilterValue(AllDesktops), false);
    }

    public static TaskbarFilterPlan OnStop(int? current, TaskbarFilterValue? remembered)
    {
        if (remembered is null)
            return TaskbarFilterPlan.None;

        if (current != AllDesktops)
            return new(null, null, true);

        return new(null, remembered, true);
    }
}

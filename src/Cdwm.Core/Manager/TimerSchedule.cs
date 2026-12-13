using Cdwm.Core.Geometry;

namespace Cdwm.Core.Manager;

public enum TimerKind
{
    Reconcile,
    DesktopSettle,
    StaleGrab,
    FirstPlacementCheck,
    DpiReplace,
    ResizeFollow,
    DragDwell,
    DesktopSwitch,
    SizeCheck,
}

// Window is default for timers that are not about one window.
public readonly record struct TimerKey(TimerKind Kind, WindowId Window = default);

public sealed class TimerSchedule
{
    private readonly Dictionary<TimerKey, (DateTimeOffset Due, long Seq)> _timers = new();
    private long _seq;

    public int Count => _timers.Count;

    public DateTimeOffset? NextDue
    {
        get
        {
            DateTimeOffset? next = null;
            foreach (var (due, _) in _timers.Values)
            {
                if (next is null || due < next)
                {
                    next = due;
                }
            }

            return next;
        }
    }

    public void Arm(TimerKey key, DateTimeOffset due) => _timers[key] = (due, _seq++);

    // A drift asks for a reconcile "within" the debounce: an earlier pending one already satisfies it.
    public void ArmNoLaterThan(TimerKey key, DateTimeOffset due)
    {
        if (_timers.TryGetValue(key, out var current) && current.Due <= due)
        {
            return;
        }

        Arm(key, due);
    }

    public bool Cancel(TimerKey key) => _timers.Remove(key);

    public void CancelWindow(WindowId window)
    {
        foreach (var key in _timers.Keys.Where(k => k.Window == window && window != default).ToList())
        {
            _timers.Remove(key);
        }
    }

    public bool IsArmed(TimerKey key) => _timers.ContainsKey(key);

    public DateTimeOffset? DueOf(TimerKey key) => _timers.TryGetValue(key, out var t) ? t.Due : null;

    public IReadOnlyList<TimerKey> TakeDue(DateTimeOffset now)
    {
        var due = _timers
            .Where(kv => kv.Value.Due <= now)
            .OrderBy(kv => kv.Value.Due)
            .ThenBy(kv => kv.Value.Seq)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var key in due)
        {
            _timers.Remove(key);
        }

        return due;
    }
}

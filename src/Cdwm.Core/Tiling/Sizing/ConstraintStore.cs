using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Sizing;

public sealed class ConstraintStore : IConstraintSource
{
    private readonly Dictionary<WindowId, Entry> _entries = [];

    public SizeConstraints Of(WindowId w) =>
        _entries.TryGetValue(w, out var e) ? new SizeConstraints(e.DeclaredMin, e.DeclaredMax, e.Learned) : SizeConstraints.None;

    public void SetDeclared(WindowId w, Size min, Size max)
    {
        var e = EntryOf(w);
        e.DeclaredMin = min;
        e.DeclaredMax = max;
    }

    public bool Observe(WindowId w, Rect requested, Rect observed, Rect workArea, TimeSpan now)
    {
        var e = EntryOf(w);
        var step = MinimumLearner.Step(
            e.Learned,
            e.Pending,
            requested.Size,
            observed.Size,
            workArea.Size,
            SizeConstraints.CapDeclared(e.DeclaredMin),
            now);
        var changed = step.Changed(e.Learned);
        e.Learned = step.Learned;
        e.Pending = step.Pending;
        e.LastObserved = now;
        return changed;
    }

    // When the overflow seen last would be learned if the window still shows it; null when none is waiting.
    public TimeSpan? LearnDue(WindowId w) =>
        _entries.TryGetValue(w, out var e) && e.Pending is { } p && p.Due > e.LastObserved ? p.Due : null;

    public bool Forget(WindowId w, Axis axis)
    {
        if (!_entries.TryGetValue(w, out var e) || e.Learned.Along(axis) == 0)
            return false;
        e.Learned = axis == Axis.Row ? e.Learned with { Width = 0 } : e.Learned with { Height = 0 };
        e.Pending = null;
        return true;
    }

    public void Remove(WindowId w) => _entries.Remove(w);

    public void InvalidateDpi(WindowId w)
    {
        if (!_entries.TryGetValue(w, out var e))
            return;
        e.Learned = default;
        e.Pending = null;
    }

    private Entry EntryOf(WindowId w)
    {
        if (!_entries.TryGetValue(w, out var e))
        {
            e = new Entry();
            _entries[w] = e;
        }
        return e;
    }

    private sealed class Entry
    {
        public Size DeclaredMin;
        public Size DeclaredMax;
        public Size Learned;
        public PendingOverflow? Pending;
        public TimeSpan LastObserved;
    }
}

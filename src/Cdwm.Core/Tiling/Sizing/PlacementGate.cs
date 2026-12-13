using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Sizing;

public readonly record struct Place(WindowId Window, Rect Rect);

// Clamp passes recompute the layout several times per action; only the last rect of each window may be written.
public sealed class PlacementBatch
{
    private readonly Dictionary<WindowId, Rect> _wanted = new();
    private readonly List<WindowId> _order = new();

    public void Want(WindowId window, Rect rect)
    {
        if (!_wanted.ContainsKey(window))
        {
            _order.Add(window);
        }

        _wanted[window] = rect;
    }

    public IReadOnlyDictionary<WindowId, Rect> Wanted => _wanted;

    public IReadOnlyList<WindowId> Order => _order;
}

public sealed class PlacementGate
{
    // DPI rounding and terminals rounding to character cells land a window one pixel off its slot.
    public const int Tolerance = 1;
    public const int DriftSlack = 2;

    private readonly record struct Hold(Rect Want, Rect At);

    private readonly Dictionary<WindowId, Rect> _applied = new();
    private readonly Dictionary<WindowId, Rect> _lastSeen = new();
    private readonly Dictionary<WindowId, Hold> _refused = new();
    private readonly Dictionary<WindowId, Hold> _pulled = new();

    public static bool InPlace(Rect observed, Rect wanted) =>
        Math.Abs(observed.X - wanted.X) <= Tolerance &&
        Math.Abs(observed.Y - wanted.Y) <= Tolerance &&
        Math.Abs(observed.Width - wanted.Width) <= Tolerance &&
        Math.Abs(observed.Height - wanted.Height) <= Tolerance;

    public static bool Drifted(Rect observed, Rect applied) =>
        Math.Abs(observed.X - applied.X) > DriftSlack ||
        Math.Abs(observed.Y - applied.Y) > DriftSlack ||
        observed.Width > applied.Width + DriftSlack ||
        observed.Height > applied.Height + DriftSlack;

    public Rect? Applied(WindowId window) => _applied.TryGetValue(window, out var rect) ? rect : null;

    // A placement written outside the batch (inside a desktop plan) still counts as the window's applied rect.
    public void NoteApplied(WindowId window, Rect rect)
    {
        _applied[window] = rect;
        _refused.Remove(window);
        _pulled.Remove(window);
    }

    public IReadOnlyList<Place> Decide(PlacementBatch batch, Func<WindowId, Rect?> observed)
    {
        var places = new List<Place>();
        foreach (var window in batch.Order)
        {
            Decide(window, batch.Wanted[window], observed(window), places);
        }

        return places;
    }

    public IReadOnlyList<Place> Decide(IReadOnlyDictionary<WindowId, Rect> wanted, Func<WindowId, Rect?> observed)
    {
        var places = new List<Place>();
        foreach (var (window, rect) in wanted)
        {
            Decide(window, rect, observed(window), places);
        }

        return places;
    }

    private void Decide(WindowId window, Rect wanted, Rect? current, List<Place> places)
    {
        _applied[window] = wanted;
        if (current is { } at)
        {
            if (InPlace(at, wanted))
            {
                _refused.Remove(window);
                _pulled.Remove(window);
                return;
            }

            // Re-asking a window that did not move only restarts its resize (cosmic-comp waits for acks).
            if (Holds(_refused, window, wanted, at) || Holds(_pulled, window, wanted, at))
            {
                return;
            }
        }

        _pulled.Remove(window);
        places.Add(new Place(window, wanted));
    }

    private static bool Holds(Dictionary<WindowId, Hold> holds, WindowId window, Rect wanted, Rect at) =>
        holds.TryGetValue(window, out var hold) && hold.Want == wanted && hold.At == at;

    // A window seen twice at the same rect away from its applied one has refused it there.
    public void NoteObserved(WindowId window, Rect observed)
    {
        var budged = !_lastSeen.TryGetValue(window, out var last) || last != observed;
        _lastSeen[window] = observed;
        if (!_applied.TryGetValue(window, out var applied))
        {
            return;
        }

        if (InPlace(observed, applied))
        {
            _refused.Remove(window);
        }
        else if (!budged)
        {
            _refused[window] = new Hold(applied, observed);
        }
    }

    // A pulled-inside window keeps its own size; it is not asked for its slot again while it stays where it was put.
    public void NotePulled(WindowId window, Rect pulledTo)
    {
        if (_applied.TryGetValue(window, out var applied))
        {
            _pulled[window] = new Hold(applied, pulledTo);
        }
    }

    public bool IsPulledAt(WindowId window, Rect observed) =>
        _pulled.TryGetValue(window, out var hold) && hold.At == observed;

    public void Remove(WindowId window)
    {
        _applied.Remove(window);
        _lastSeen.Remove(window);
        _refused.Remove(window);
        _pulled.Remove(window);
    }
}

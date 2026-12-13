using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Manager;

// Windows reports CosmicDWM's own placements back as location changes; those must not read as user moves.
internal sealed class EchoFilter
{
    private readonly TimeSpan _window;
    private readonly Dictionary<WindowId, List<(Rect Rect, DateTimeOffset Until)>> _expected = [];
    private readonly Dictionary<WindowId, DateTimeOffset> _flying = [];

    public EchoFilter(TimeSpan window) => _window = window;

    public void Expect(WindowId window, Rect rect, DateTimeOffset now)
    {
        if (!_expected.TryGetValue(window, out var list))
        {
            list = [];
            _expected[window] = list;
        }

        list.Add((rect, now + _window));
    }

    // A match consumes that placement and every older one: the window has moved past them.
    public bool IsEcho(WindowId window, Rect observed, DateTimeOffset now)
    {
        if (!_expected.TryGetValue(window, out var list))
            return false;

        list.RemoveAll(e => e.Until < now);
        var index = list.FindLastIndex(e => PlacementGate.InPlace(observed, e.Rect));
        if (index >= 0)
            list.RemoveRange(0, index + 1);
        if (list.Count == 0)
            _expected.Remove(window);
        return index >= 0;
    }

    // Every position an animated placement passes through reads as an echo until it has landed.
    public void Fly(WindowId window, DateTimeOffset until) => _flying[window] = until;

    public void Land(WindowId window) => _flying.Remove(window);

    public bool InFlight(WindowId window, DateTimeOffset now)
    {
        if (!_flying.TryGetValue(window, out var until))
            return false;
        if (now <= until)
            return true;

        _flying.Remove(window);
        return false;
    }

    public void Remove(WindowId window)
    {
        _expected.Remove(window);
        _flying.Remove(window);
    }
}

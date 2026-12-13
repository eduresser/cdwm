using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Manager;

// What one event asks for: layouts may run several times, so only the last wanted rect of a window survives.
internal sealed class CommandBatch
{
    private readonly Dictionary<WindowId, Rect> _wanted = [];
    private readonly List<WindowId> _order = [];
    private readonly HashSet<WindowId> _restoreFirst = [];
    private readonly Dictionary<WindowId, Rect> _forced = [];
    private readonly List<Command> _commands = [];

    public IReadOnlyList<Command> Commands => _commands;

    // Re-placements the gate must not veto: a timed second write of a rect already applied, or a pull inside.
    public IReadOnlyDictionary<WindowId, Rect> Forced => _forced;

    public void Reset()
    {
        _wanted.Clear();
        _order.Clear();
        _restoreFirst.Clear();
        _forced.Clear();
        _commands.Clear();
    }

    public void Want(WindowId window, Rect rect)
    {
        if (_wanted.TryAdd(window, rect))
            _order.Add(window);
        else
            _wanted[window] = rect;
    }

    public bool TryTake(WindowId window, out Rect rect)
    {
        if (!_wanted.Remove(window, out rect))
            return false;
        _order.Remove(window);
        return true;
    }

    public void RestoreFirst(WindowId window) => _restoreFirst.Add(window);

    public bool IsRestoreFirst(WindowId window) => _restoreFirst.Contains(window);

    public void Force(WindowId window, Rect rect) => _forced[window] = rect;

    public void Emit(Command command) => _commands.Add(command);

    public PlacementBatch ToPlacements(Func<WindowId, Rect, bool> held)
    {
        var batch = new PlacementBatch();
        foreach (var window in _order)
        {
            if (!held(window, _wanted[window]))
                batch.Want(window, _wanted[window]);
        }

        return batch;
    }
}

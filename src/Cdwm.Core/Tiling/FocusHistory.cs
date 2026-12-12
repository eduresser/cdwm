using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

// Most recent first.
public sealed class FocusHistory
{
    private readonly List<WindowId> _windows = [];

    public int Count => _windows.Count;

    public IReadOnlyList<WindowId> Windows => _windows;

    public void Touch(WindowId window)
    {
        _windows.Remove(window);
        _windows.Insert(0, window);
    }

    public bool Remove(WindowId window) => _windows.Remove(window);

    public int IndexOf(WindowId window) => _windows.IndexOf(window);

    public WindowId? MostRecent(Func<WindowId, bool> where)
    {
        foreach (var window in _windows)
        {
            if (where(window))
                return window;
        }

        return null;
    }
}

using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

// The last floating rect of each window, kept while it is tiled so floating it again puts it back there.
public sealed class FloatingMemory
{
    private readonly Dictionary<WindowId, Rect> _rects = [];

    public int Count => _rects.Count;

    public void Remember(WindowId window, Rect rect) => _rects[window] = rect;

    public bool TryGet(WindowId window, out Rect rect) => _rects.TryGetValue(window, out rect);

    public bool Forget(WindowId window) => _rects.Remove(window);
}

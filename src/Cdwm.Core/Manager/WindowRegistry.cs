using Cdwm.Core.Geometry;
using Cdwm.Core.Windows;

namespace Cdwm.Core.Manager;

public enum WindowState
{
    Tiled,
    Floating,
    Minimized,
    Maximized,
    Fullscreen,
    Unmanaged,
}

public sealed class TrackedWindow
{
    internal TrackedWindow(WindowSnapshot snapshot, Classification classification)
    {
        Snapshot = snapshot;
        Classification = classification;
        Frame = snapshot.VisibleFrame;
    }

    public WindowId Id => Snapshot.Id;

    public WindowSnapshot Snapshot { get; internal set; }

    public Classification Classification { get; internal set; }

    // Null while the window is unmanaged: ignored by the rules or refused by Windows.
    public SpaceKey? Space { get; internal set; }

    public bool Unmanaged => Space is null;

    // Last observed visible frame, or the last placement sent while no newer observation arrived.
    public Rect Frame { get; internal set; }

    public bool Fullscreen { get; internal set; }

    // Monotonic focus stamp across every space: the most recent window of a desktop wins across monitors.
    public long FocusStamp { get; internal set; }

    // Windows refused a placement (UIPI): never managed again while it lives.
    public bool Denied { get; internal set; }
}

public sealed class WindowRegistry
{
    private readonly Dictionary<WindowId, TrackedWindow> _windows = [];

    public int Count => _windows.Count;

    public IEnumerable<TrackedWindow> All => _windows.Values;

    public bool Contains(WindowId window) => _windows.ContainsKey(window);

    public TrackedWindow? Get(WindowId window) => _windows.GetValueOrDefault(window);

    public IEnumerable<TrackedWindow> In(SpaceKey space) => _windows.Values.Where(w => w.Space == space);

    internal TrackedWindow Add(WindowSnapshot snapshot, Classification classification)
    {
        var tracked = new TrackedWindow(snapshot, classification);
        _windows[snapshot.Id] = tracked;
        return tracked;
    }

    internal bool Remove(WindowId window) => _windows.Remove(window);
}

using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling.DragDrop;
using Cdwm.Core.Tiling.Navigation;

namespace Cdwm.Core.Manager;

public enum DragMode
{
    // Grabbed, but neither a move nor a resize has been seen yet.
    Pending,
    Move,
    Resize,
    Floating,
}

// One move/size loop. Windows may lose its end event, so the last activity lets a reconcile finish it.
internal sealed class DragState
{
    public DragState(WindowId window, SpaceKey space, Rect? slot, DateTimeOffset now)
    {
        Window = window;
        Space = space;
        Slot = slot;
        LastActivity = now;
        Mode = slot is null ? DragMode.Floating : DragMode.Pending;
    }

    public WindowId Window { get; }

    public SpaceKey Space { get; }

    // Where the window was tiled when the grab began; null for a floating window.
    public Rect? Slot { get; }

    public DragMode Mode { get; set; }

    public DateTimeOffset LastActivity { get; set; }

    public DragSession? Move { get; set; }

    public MouseResizeSession? Resize { get; set; }

    public Rect? Preview { get; set; }

    // Desktop changes are reported while the pointer crosses; only the last one is settled after the drop.
    public Guid? MovedToDesktop { get; set; }

    public HashSet<WindowId> Followers { get; } = [];

    // Stack members waiting off screen while the grabbed member is dragged, with the slot they left.
    public Dictionary<WindowId, Rect> Parked { get; } = [];

    public DateTimeOffset? LastFollow { get; set; }

    public bool SizeChanged(Rect observed) =>
        Slot is { } slot
        && (Math.Abs(observed.Width - slot.Width) > 1 || Math.Abs(observed.Height - slot.Height) > 1);
}

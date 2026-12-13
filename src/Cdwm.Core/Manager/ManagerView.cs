using Cdwm.Core.Geometry;
using Cdwm.Core.Overlays;
using Cdwm.Core.Tiling;
using Cdwm.Core.Workspaces;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Manager;

public sealed record StackBar(Rect Slot, IReadOnlyList<WindowId> Members, int ActiveIndex, double Scale, Guid DesktopId)
{
    public bool Equals(StackBar? other) =>
        other is not null && Slot == other.Slot && ActiveIndex == other.ActiveIndex && Scale.Equals(other.Scale)
        && DesktopId == other.DesktopId && Members.SequenceEqual(other.Members);

    public override int GetHashCode() => HashCode.Combine(Slot, ActiveIndex, Members.Count, DesktopId);
}

// What the overlays show; the platform adds the accent colour and OS family to build the outline input.
public sealed record OverlayScene(
    OutlineSettings Outline,
    double Scale,
    OutlineTarget? Selection,
    OutlineTarget? SwapOrigin,
    bool DragActive,
    bool TabBarEnabled,
    int TabBarHeight,
    IReadOnlyList<StackBar> Stacks,
    Rect? DropPreview)
{
    public bool Equals(OverlayScene? other) =>
        other is not null && Outline == other.Outline && Scale.Equals(other.Scale) && Selection == other.Selection
        && SwapOrigin == other.SwapOrigin && DragActive == other.DragActive && TabBarEnabled == other.TabBarEnabled
        && TabBarHeight == other.TabBarHeight && DropPreview == other.DropPreview && Stacks.SequenceEqual(other.Stacks);

    public override int GetHashCode() => HashCode.Combine(Outline, Selection, Stacks.Count, DropPreview);
}

public sealed class ManagerView
{
    private readonly WindowManager _manager;

    internal ManagerView(WindowManager manager) => _manager = manager;

    public WindowRegistry Windows => _manager.Registry;

    public IReadOnlyCollection<SpaceKey> Spaces => _manager.SpaceMap.Keys.ToList();

    public CoreSettings Settings => _manager.CurrentSettings;

    public DesktopLayout Layout => _manager.Desktops;

    public IReadOnlyList<MonitorInfo> Monitors => _manager.MonitorList;

    // The last managed window Windows reported in the foreground.
    public WindowId? Focused => _manager.FocusedWindow;

    public SpaceKey SpaceOnScreen => _manager.SpaceOnScreenKey();

    public Space? Space(SpaceKey key) => _manager.SpaceMap.GetValueOrDefault(key);

    public Space? SpaceOf(WindowId window) =>
        _manager.Registry.Get(window)?.Space is { } key ? Space(key) : null;

    public bool IsDirty(SpaceKey key) => _manager.Dirty.Contains(key);

    // The window in a move/size loop, if any.
    public WindowId? DraggedWindow => _manager.Drag?.Window;

    public DragMode? DragMode => _manager.Drag?.Mode;

    public WindowState? StateOf(WindowId window)
    {
        var tracked = _manager.Registry.Get(window);
        if (tracked is null)
            return null;
        if (SpaceOf(window) is not { } space)
            return WindowState.Unmanaged;
        if (space.IsMinimized(window))
            return WindowState.Minimized;
        if (space.IsMaximized(window))
            return tracked.Fullscreen ? WindowState.Fullscreen : WindowState.Maximized;
        return space.Tree.LeafOf(window) is not null ? WindowState.Tiled : WindowState.Floating;
    }
}

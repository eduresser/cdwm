using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Windows;
using Cdwm.Core.Workspaces;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Manager;

public sealed record MonitorInfo(string Id, Rect Bounds, Rect WorkArea, int Dpi, bool IsPrimary);

public enum PlacementError
{
    AccessDenied,
    WindowGone,
    Other,
}

public abstract record CoreEvent;

public sealed record Startup(
    IReadOnlyList<WindowSnapshot> BottomToTop,
    WindowId? Foreground,
    IReadOnlyDictionary<WindowId, Guid> DesktopOf,
    IReadOnlyList<MonitorInfo> Monitors,
    DesktopLayout Layout,
    DesktopCapabilities Capabilities) : CoreEvent;

public sealed record WindowShown(WindowSnapshot Window, Guid? Desktop) : CoreEvent;

public sealed record WindowHidden(WindowId Window) : CoreEvent;

public sealed record WindowDestroyed(WindowId Window) : CoreEvent;

public sealed record CloakChanged(WindowSnapshot Window, Guid? Desktop) : CoreEvent;

// Null when the foreground is the desktop or could not be read.
public sealed record ForegroundChanged(WindowSnapshot? Window) : CoreEvent;

public sealed record MinimizeStarted(WindowId Window) : CoreEvent;

public sealed record MinimizeEnded(WindowSnapshot Window, Guid? Desktop) : CoreEvent;

// Also raised for full-screen transitions.
public sealed record MaximizeChanged(WindowSnapshot Window) : CoreEvent;

public sealed record MoveSizeStarted(WindowId Window) : CoreEvent;

public sealed record MoveSizeEnded(WindowId Window) : CoreEvent;

public sealed record DragMoved(WindowId Window, Point Cursor) : CoreEvent;

// A tab was dragged off its stack's tab bar; the move that follows carries only that window.
public sealed record TabTearOffRequested(WindowId Window) : CoreEvent;

public sealed record LocationChanged(WindowId Window, Rect VisibleFrame) : CoreEvent;

public sealed record TitleChanged(WindowSnapshot Window, Guid? Desktop) : CoreEvent;

public sealed record WindowDesktopChanged(WindowId Window, Guid Desktop) : CoreEvent;

public sealed record MinimumMeasured(WindowId Window, SizeLimits Limits) : CoreEvent;

public sealed record DesktopsChanged(DesktopLayout Layout, DesktopCapabilities Capabilities) : CoreEvent;

public sealed record MonitorsChanged(IReadOnlyList<MonitorInfo> Monitors) : CoreEvent;

public sealed record ActionRequested(KeyAction Action) : CoreEvent;

public sealed record TilingToggleRequested : CoreEvent;

public sealed record SettingsChanged(CoreSettings Settings) : CoreEvent;

public sealed record PlacementFailed(WindowId Window, PlacementError Error) : CoreEvent;

public sealed record ReconcileSnapshot(
    IReadOnlyList<WindowSnapshot> Alive,
    IReadOnlyDictionary<WindowId, Guid> DesktopOf,
    bool LeftButtonDown,
    WindowId? Foreground = null) : CoreEvent;

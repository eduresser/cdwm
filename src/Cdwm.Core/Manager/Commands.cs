using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Settings;
using Cdwm.Core.Tiling.Sizing;
using Cdwm.Core.Workspaces;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Manager;

public abstract record Command;

public sealed record PlaceWindow(WindowId Window, Rect VisibleFrame, bool RestoreFirst, bool Animate = false, int DurationMs = 0)
    : Command
{
    public static PlaceWindow From(Place place, bool restoreFirst) => new(place.Window, place.Rect, restoreFirst);
}

public sealed record FocusWindowCommand(WindowId Window) : Command;

public sealed record RaiseWindow(WindowId Window) : Command;

public sealed record CloseWindow(WindowId Window) : Command;

public sealed record SetMaximized(WindowId Window, bool Maximized) : Command;

public sealed record RunDesktopPlan(WorkspacePlan Plan, LaunchKind? ThenLaunch = null) : Command;

// Overlays has no single scene type yet (border plan, tab bars and drop preview are separate); the manager fills it.
public sealed record UpdateOverlays(object Model) : Command;

// The manager owns the settings, so the launcher receives the overrides with the kind.
public sealed record LaunchApp(LaunchKind Kind, LaunchOverrides Overrides) : Command;

public sealed record SetTrayState(bool TilingOn, TrayDegradations Degradations) : Command;

public sealed record PersistSettings(CoreSettings Settings) : Command;

public sealed record CollectReconcileSnapshot : Command;

// Measures the window's minimum size off the manager's thread, then puts it back at VisibleFrame.
public sealed record ProbeMinimum(WindowId Window, Rect VisibleFrame) : Command;

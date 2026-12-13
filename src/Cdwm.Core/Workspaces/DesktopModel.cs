using Cdwm.Core.Geometry;

namespace Cdwm.Core.Workspaces;

public sealed record DesktopInfo(Guid Id, string? Name)
{
    public bool IsNamed => !string.IsNullOrEmpty(Name);
}

public sealed record DesktopLayout(IReadOnlyList<DesktopInfo> Desktops, int CurrentIndex)
{
    public DesktopInfo? Current =>
        CurrentIndex >= 0 && CurrentIndex < Desktops.Count ? Desktops[CurrentIndex] : null;
}

public sealed record DesktopCapabilities(bool Available, bool CanReorder, bool AnimatedSwitch, string? UnavailableReason)
{
    public static DesktopCapabilities Unavailable(string reason) => new(false, false, false, reason);
}

public abstract record DesktopRef
{
    private DesktopRef()
    {
    }

    public sealed record Existing(Guid Id) : DesktopRef;

    public sealed record Created : DesktopRef;
}

public abstract record DesktopOp;

public sealed record RemoveDesktop(Guid Id, Guid Fallback) : DesktopOp;

public sealed record CreateDesktop(int Index) : DesktopOp;

public sealed record MoveWindowToDesktop(WindowId Window, DesktopRef Target) : DesktopOp;

// Applied once the window has left the desktop on screen, so it never changes size where the user can see it.
public sealed record PlaceWindowOp(WindowId Window, Rect VisibleFrame, bool RestoreFirst = false) : DesktopOp;

public sealed record SwitchDesktop(DesktopRef Target) : DesktopOp;

public sealed record FocusWindow(WindowId Window) : DesktopOp;

public sealed record WorkspacePlan(IReadOnlyList<DesktopOp> Ops)
{
    public static WorkspacePlan None { get; } = new(Array.Empty<DesktopOp>());

    public bool IsEmpty => Ops.Count == 0;
}

using Cdwm.Core.Workspaces;

namespace Cdwm.Platform.Windows.VirtualDesktops;

// Called only from the service's STA thread. Every member may throw; the service retries and degrades.
internal interface IVirtualDesktopBackend : IDisposable
{
    DesktopBackendKind Kind { get; }

    bool CanReorder { get; }

    bool AnimatedSwitch { get; }

    // Creates (or re-creates after an Explorer restart) the shell service provider and the desktop managers.
    void Connect();

    DesktopLayout ReadLayout();

    Guid CreateDesktop();

    void MoveDesktop(Guid desktop, int index);

    void RemoveDesktop(Guid desktop, Guid fallback);

    void SwitchDesktop(Guid desktop, bool animated);

    void MoveWindowToDesktop(nint hwnd, Guid desktop, bool ownWindow);

    Guid? GetWindowDesktopId(nint hwnd);
}

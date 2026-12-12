using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

// Layout rects are visible frames; Windows positions the outer rect, which includes the invisible resize border.
// No flag here suppresses WM_WINDOWPOSCHANGING, so the app's own minimum size always clamps the request.
public sealed class WindowPlacer
{
    private const string Area = "placer";

    private const uint PlaceFlags =
        Native.SWP_NOACTIVATE | Native.SWP_NOZORDER | Native.SWP_NOOWNERZORDER |
        Native.SWP_NOCOPYBITS | Native.SWP_ASYNCWINDOWPOS;

    private readonly ILog _log;

    public WindowPlacer(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public PlacementError? Place(WindowId window, Rect visibleFrame, bool restoreFirst)
    {
        var hwnd = (nint)window.Value;
        try
        {
            if (!Native.IsWindow(hwnd))
                return PlacementError.WindowGone;

            var outer = OuterRect(hwnd, visibleFrame);
            if (restoreFirst && (Native.IsZoomed(hwnd) || Native.IsIconic(hwnd)))
                return RestoreTo(hwnd, window, outer);

            if (Native.SetWindowPos(hwnd, 0, outer.X, outer.Y, outer.Width, outer.Height, PlaceFlags))
                return null;
            return Failure(hwnd, window, "placement");
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"placing window {window} failed", ex);
            return PlacementError.Other;
        }
    }

    public PlacementError? SetMaximized(WindowId window, bool maximized)
    {
        var hwnd = (nint)window.Value;
        try
        {
            if (!Native.IsWindow(hwnd))
                return PlacementError.WindowGone;
            if (Native.ShowWindowAsync(hwnd, maximized ? Native.SW_MAXIMIZE : Native.SW_SHOWNOACTIVATE))
                return null;
            return Native.IsWindow(hwnd) ? PlacementError.Other : PlacementError.WindowGone;
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"changing maximized state of window {window} failed", ex);
            return PlacementError.Other;
        }
    }

    public PlacementError? Close(WindowId window)
    {
        var hwnd = (nint)window.Value;
        try
        {
            if (!Native.IsWindow(hwnd))
                return PlacementError.WindowGone;
            if (Native.PostMessageW(hwnd, Native.WM_CLOSE, 0, 0))
                return null;
            return Failure(hwnd, window, "close request");
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"closing window {window} failed", ex);
            return PlacementError.Other;
        }
    }

    // A window whose frame cannot be read is placed without border compensation rather than not at all.
    private static unsafe Rect OuterRect(nint hwnd, Rect visible)
    {
        if (!Native.GetWindowRect(hwnd, out var window))
            return visible;

        Native.RECT frame;
        if (Native.Failed(Native.DwmGetWindowAttribute(
                hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, &frame, (uint)sizeof(Native.RECT))))
            return visible;

        return AddShadow(visible, window, frame);
    }

    private static Rect AddShadow(Rect visible, Native.RECT window, Native.RECT frame) =>
        Rect.FromEdges(
            visible.X - Math.Max(0, frame.Left - window.Left),
            visible.Y - Math.Max(0, frame.Top - window.Top),
            visible.Right + Math.Max(0, window.Right - frame.Right),
            visible.Bottom + Math.Max(0, window.Bottom - frame.Bottom));

    // GlazeWM's route: SetWindowPos on a zoomed window keeps it maximized, so the restore carries the target as the
    // normal position. The shadow was measured in the maximized state; the next observed frame corrects any residue.
    private PlacementError? RestoreTo(nint hwnd, WindowId window, Rect outer)
    {
        var placement = new Native.WINDOWPLACEMENT { length = (uint)Marshal.SizeOf<Native.WINDOWPLACEMENT>() };
        if (!Native.GetWindowPlacement(hwnd, ref placement))
            return Failure(hwnd, window, "reading placement");

        placement.flags = Native.WPF_ASYNCWINDOWPLACEMENT;
        placement.showCmd = (uint)Native.SW_SHOWNOACTIVATE;
        placement.rcNormalPosition = Native.RECT.From(ToWorkspace(hwnd, outer));
        if (Native.SetWindowPlacement(hwnd, placement))
            return null;
        return Failure(hwnd, window, "restore");
    }

    // The normal position is in workspace coordinates (relative to the work area) except for tool windows.
    private static Rect ToWorkspace(nint hwnd, Rect outer)
    {
        var exStyle = (uint)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        if ((exStyle & Native.WS_EX_TOOLWINDOW) != 0)
            return outer;

        var monitor = Native.MonitorFromRect(Native.RECT.From(outer), Native.MONITOR_DEFAULTTONEAREST);
        var info = new Native.MONITORINFO { cbSize = (uint)Marshal.SizeOf<Native.MONITORINFO>() };
        if (monitor == 0 || !Native.GetMonitorInfoW(monitor, ref info))
            return outer;
        return outer.Offset(info.rcMonitor.Left - info.rcWork.Left, info.rcMonitor.Top - info.rcWork.Top);
    }

    private PlacementError Failure(nint hwnd, WindowId window, string operation)
    {
        var error = Marshal.GetLastPInvokeError();
        var result = error switch
        {
            Native.ERROR_ACCESS_DENIED => PlacementError.AccessDenied,
            Native.ERROR_INVALID_WINDOW_HANDLE => PlacementError.WindowGone,
            _ when !Native.IsWindow(hwnd) => PlacementError.WindowGone,
            _ => PlacementError.Other,
        };
        if (result != PlacementError.WindowGone)
            _log.Warn(Area, $"{operation} of window {window} refused (error {error})");
        return result;
    }
}

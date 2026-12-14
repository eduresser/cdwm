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

            if (MovesLeadingEdge(hwnd, outer, out var current))
            {
                // A window whose left or top edge moves while it resizes reads it as a drag of that edge: consoles
                // then keep the far side of their text in view and, once they rewrap, show an empty viewport. Sized
                // in place first and moved after, it is an ordinary resize followed by a move.
                if (!Native.SetWindowPos(hwnd, 0, current.Left, current.Top, outer.Width, outer.Height, PlaceFlags))
                    return Failure(hwnd, window, "placement");
                if (Native.SetWindowPos(hwnd, 0, outer.X, outer.Y, 0, 0, PlaceFlags | Native.SWP_NOSIZE))
                    return null;
                return Failure(hwnd, window, "placement");
            }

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

    // Visible frame and shadow of a normal (not minimized or maximized) window, or null when they cannot be read.
    internal static (Rect Visible, Shadow Shadow)? ReadFrame(nint hwnd)
    {
        if (!Native.IsWindow(hwnd) || Native.IsIconic(hwnd) || Native.IsZoomed(hwnd))
            return null;
        return ReadBounds(hwnd) is var (window, frame) ? (frame.ToRect(), Shadow.Between(window, frame)) : null;
    }

    // One step of a slide: no restore, no failure classification; the final step goes through Place.
    internal static bool Step(nint hwnd, Rect visibleFrame, Shadow shadow)
    {
        var outer = shadow.AddTo(visibleFrame);
        return Native.SetWindowPos(hwnd, 0, outer.X, outer.Y, outer.Width, outer.Height, PlaceFlags);
    }

    private static bool MovesLeadingEdge(nint hwnd, Rect outer, out Native.RECT current)
    {
        if (!Native.GetWindowRect(hwnd, out current))
            return false;
        var resized = current.Right - current.Left != outer.Width || current.Bottom - current.Top != outer.Height;
        return resized && (current.Left != outer.X || current.Top != outer.Y);
    }

    // A window whose frame cannot be read is placed without border compensation rather than not at all.
    internal static Rect OuterRect(nint hwnd, Rect visible) =>
        ReadBounds(hwnd) is var (window, frame) ? Shadow.Between(window, frame).AddTo(visible) : visible;

    private static unsafe (Native.RECT Window, Native.RECT Frame)? ReadBounds(nint hwnd)
    {
        if (!Native.GetWindowRect(hwnd, out var window))
            return null;

        Native.RECT frame;
        if (Native.Failed(Native.DwmGetWindowAttribute(
                hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, &frame, (uint)sizeof(Native.RECT))))
            return null;
        return (window, frame);
    }

    // The invisible resize border around the visible frame.
    internal readonly record struct Shadow(int Left, int Top, int Right, int Bottom)
    {
        public static Shadow Between(Native.RECT window, Native.RECT frame) => new(
            Math.Max(0, frame.Left - window.Left),
            Math.Max(0, frame.Top - window.Top),
            Math.Max(0, window.Right - frame.Right),
            Math.Max(0, window.Bottom - frame.Bottom));

        public Rect AddTo(Rect visible) =>
            Rect.FromEdges(visible.X - Left, visible.Y - Top, visible.Right + Right, visible.Bottom + Bottom);
    }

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

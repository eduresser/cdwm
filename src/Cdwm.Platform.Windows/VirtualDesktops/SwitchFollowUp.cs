using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Platform.Windows.Interop;
using Cdwm.Platform.Windows.Overlays;

namespace Cdwm.Platform.Windows.VirtualDesktops;

// What every observed desktop switch (CDWM's or native) needs from the platform: CDWM's own windows follow the
// desktop on screen, and the window the manager refocused gets the foreground back once if the shell takes it
// right after the switch. Observe and NoteFocusRequested run on the manager's thread only.
internal sealed class SwitchFollowUp
{
    private const string Area = "desktops";

    public static readonly TimeSpan RefocusGuard = TimeSpan.FromMilliseconds(1500);

    private static readonly HashSet<string> ShellSurfaces = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW",
    };

    [ThreadStatic]
    private static IPublicVirtualDesktopManager? t_desktops;

    private readonly Action<Action> _postToUi;
    private readonly TimeProvider _time;
    private readonly ILog _log;

    private Guid _current;
    private DateTimeOffset _switchedAt = DateTimeOffset.MinValue;
    private WindowId? _refocused;

    public SwitchFollowUp(Action<Action> postToUi, ILog log, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(postToUi);
        ArgumentNullException.ThrowIfNull(log);
        _postToUi = postToUi;
        _log = log;
        _time = time ?? TimeProvider.System;
    }

    // Call before the manager handles the event, so the own windows are moved before the overlays it then
    // emits are shown. Returns the window to focus again, if any.
    public WindowId? Observe(CoreEvent e)
    {
        switch (e)
        {
            case Startup startup:
                _current = startup.Layout.Current?.Id ?? Guid.Empty;
                return null;
            case DesktopsChanged changed:
                OnLayout(changed.Layout.Current?.Id ?? Guid.Empty);
                return null;
            case ForegroundChanged foreground:
                return OnForeground(foreground.Window?.Id, foreground.Window?.ClassName);
            default:
                return null;
        }
    }

    public void NoteFocusRequested(WindowId window)
    {
        if (WithinGuard())
            _refocused = window;
    }

    private void OnLayout(Guid current)
    {
        if (current == Guid.Empty || current == _current)
            return;

        _current = current;
        _switchedAt = _time.GetUtcNow();
        _refocused = null;
        _postToUi(() => MoveOwnWindows(current));
    }

    private WindowId? OnForeground(WindowId? window, string? className)
    {
        if (_refocused is not { } target || window == target)
            return null;

        if (!WithinGuard())
        {
            _refocused = null;
            return null;
        }

        // Anything other than a shell surface is the user (or the app) choosing focus: leave it.
        _refocused = null;
        return className is not null && ShellSurfaces.Contains(className) ? target : null;
    }

    private bool WithinGuard() => _time.GetUtcNow() - _switchedAt <= RefocusGuard;

    // UI thread: the public desktop API accepts the calling process's own windows only.
    private void MoveOwnWindows(Guid desktopId)
    {
        try
        {
            var moved = 0;
            var failed = 0;
            foreach (var hwnd in OwnTopLevelWindows())
            {
                if (DesktopOf(hwnd) is not { } on || on == desktopId)
                    continue;

                if (LayeredOverlayWindow.MoveToCurrentDesktop(hwnd, desktopId, _log))
                    moved++;
                else
                    failed++;
            }

            if (failed > 0)
                _log.Warn(Area, $"{failed} of {moved + failed} own windows did not follow desktop {desktopId:D}");
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"moving own windows to desktop {desktopId:D} failed", ex);
        }
    }

    // Null when the window has no desktop (hidden helper windows, never shown): nothing to move.
    private Guid? DesktopOf(nint hwnd)
    {
        try
        {
            var desktops = t_desktops ??= CreateDesktopManager();
            var id = desktops.GetWindowDesktopId(hwnd);
            return id == Guid.Empty ? null : id;
        }
        catch (COMException)
        {
            return null;
        }
        catch (Exception ex)
        {
            t_desktops = null;
            _log.Warn(Area, $"reading the desktop of own window 0x{hwnd:X} failed ({ex.GetType().Name}: 0x{ex.HResult:X8})");
            return null;
        }
    }

    private static IPublicVirtualDesktopManager CreateDesktopManager()
    {
        var type = Type.GetTypeFromCLSID(new Guid(Native.CLSID_VirtualDesktopManager), throwOnError: true)!;
        return (IPublicVirtualDesktopManager)Activator.CreateInstance(type)!;
    }

    private unsafe List<nint> OwnTopLevelWindows()
    {
        var handles = new List<nint>();
        var handle = GCHandle.Alloc(handles);
        try
        {
            if (!Native.EnumWindows(&CollectOwnWindow, GCHandle.ToIntPtr(handle)))
                _log.Warn(Area, $"own window enumeration stopped early (error {Marshal.GetLastPInvokeError()})");
        }
        finally
        {
            handle.Free();
        }

        return handles;
    }

    [UnmanagedCallersOnly]
    private static int CollectOwnWindow(nint hwnd, nint state)
    {
        try
        {
            if (Native.GetWindowThreadProcessId(hwnd, out var pid) != 0 && pid == (uint)Environment.ProcessId
                && GCHandle.FromIntPtr(state).Target is List<nint> handles)
            {
                handles.Add(hwnd);
            }

            return 1;
        }
        catch (Exception)
        {
            return 0;
        }
    }
}

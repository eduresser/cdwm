using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Windows;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

// Other processes' WM_GETMINMAXINFO cannot be sent across processes, but a synchronous SetWindowPos to width 1 makes
// Windows apply it at once: the frame right after has the app's minimum width. The window is put back before
// returning. Only the width: a terminal squeezed to one row pushes its visible lines into the scrollback for good.
// The calls wait for the app, so only the start-up enumeration probes on the caller's thread; a new window is probed
// by MinimumProbeWorker once it is in its slot.
// Windows gives no declared minimum, so a measured one is remembered per kind of window (process, class and DPI):
// every later window of that kind is placed with it at once, never squeezed. Only measured minimums are shared;
// one learned from a refusal stays with its window.
public sealed class MinimumProbe
{
    private const string StoreFrameClass = "ApplicationFrameWindow";

    private const uint ProbeFlags = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER;
    private const uint PingTimeoutMs = 100;

    private readonly Action<string> _log;
    private readonly object _gate = new();
    private readonly Dictionary<WindowId, SizeLimits?> _results = [];
    private readonly Dictionary<Kind, SizeLimits> _byKind = [];

    // A Store frame names its app only once it hosts it; before that every Store app would share one kind.
    private readonly record struct Kind(string Process, string Class, uint Dpi)
    {
        public static Kind? Of(nint hwnd, string process, string className, string? hosted)
        {
            if (className == StoreFrameClass && string.IsNullOrEmpty(hosted))
                return null;
            var dpi = Native.GetDpiForWindow(hwnd);
            return dpi == 0 ? null : new Kind(hosted is { Length: > 0 } ? hosted : process, className, dpi);
        }
    }

    public MinimumProbe(Action<string>? log = null) => _log = log ?? (_ => { });

    public SizeLimits? Known(WindowId id)
    {
        lock (_gate)
            return _results.TryGetValue(id, out var limits) ? limits : null;
    }

    // The minimum measured on another window of the same kind, when there is one.
    public SizeLimits? KnownForKind(nint hwnd, string process, string className, string? hosted)
    {
        if (Kind.Of(hwnd, process, className, hosted) is not { } kind)
            return null;
        lock (_gate)
            return _byKind.TryGetValue(kind, out var limits) ? limits : null;
    }

    public bool WasProbed(WindowId id)
    {
        lock (_gate)
            return _results.ContainsKey(id);
    }

    // Start-up only: the window is put back where it was found.
    public WindowSnapshot FirstSeen(WindowSnapshot snapshot)
    {
        if (WasProbed(snapshot.Id) || snapshot.Cloak != CloakState.None)
            return snapshot;
        var limits = Probe(snapshot, restoreTo: null);
        return limits is null ? snapshot : snapshot with { DeclaredLimits = limits };
    }

    // The window is put back at restoreTo (a visible frame), not where it was read: a placement still in flight to
    // the app lands there whichever of the two the app handles first.
    public SizeLimits? Probe(WindowSnapshot snapshot, Rect? restoreTo)
    {
        SizeLimits? limits = null;
        try
        {
            if (Eligible(snapshot))
                limits = Measure((nint)snapshot.Id.Value, snapshot, restoreTo);
        }
        catch (Exception ex)
        {
            _log($"minimum probe of window {snapshot.Id} ({snapshot.ProcessName}, {snapshot.ClassName}) failed ({ex.GetType().Name}: {ex.Message})");
        }

        var kind = limits is null ? null : Kind.Of((nint)snapshot.Id.Value, snapshot.ProcessName, snapshot.ClassName, snapshot.HostedProcessName);
        lock (_gate)
        {
            _results[snapshot.Id] = limits;
            if (kind is { } measured)
                _byKind[measured] = limits!.Value;
        }

        return limits;
    }

    public void Forget(WindowId id)
    {
        lock (_gate)
            _results.Remove(id);
    }

    private static bool Eligible(WindowSnapshot s) =>
        s.IsTopLevel
        && !s.IsOwnProcess
        && s.Cloak == CloakState.None
        && s.Style.HasFlag(WindowStyles.Visible)
        && s.Style.HasFlag(WindowStyles.ThickFrame)
        && !s.IsMinimized
        && !s.IsMaximized
        && !WindowClassifier.IsFullscreen(s)
        && (s.IsElevated == false || ElevationProbe.IsCdwmElevated);

    private SizeLimits? Measure(nint hwnd, WindowSnapshot s, Rect? restoreTo)
    {
        if (!Native.IsWindow(hwnd) || Native.IsHungAppWindow(hwnd))
            return null;
        // SetWindowPos has no timeout: a thread still busy creating the window would stall the caller.
        if (Native.SendMessageTimeoutW(hwnd, Native.WM_NULL, 0, 0, Native.SMTO_ABORTIFHUNG, PingTimeoutMs, out _) == 0)
        {
            _log($"minimum probe skipped: window {s.Id} ({s.ProcessName}, {s.ClassName}) not responding");
            return null;
        }

        if (!Native.GetWindowRect(hwnd, out var original))
            return null;
        var outer = restoreTo is { } visible ? WindowPlacer.OuterRect(hwnd, visible) : original.ToRect();
        if (!Native.SetWindowPos(hwnd, 0, outer.X, outer.Y, 1, outer.Height, ProbeFlags))
            return null;

        bool read;
        Rect probed;
        try
        {
            read = TryReadFrame(hwnd, out probed);
        }
        finally
        {
            if (!Native.SetWindowPos(hwnd, 0, outer.X, outer.Y, outer.Width, outer.Height, ProbeFlags))
                _log($"minimum probe: restoring window {s.Id} ({s.ProcessName}, {s.ClassName}) failed (error {Marshal.GetLastPInvokeError()})");
        }

        return read ? Interpret(hwnd, probed.Size) : null;
    }

    // Empty limits when the app keeps Windows' own minimum: measured, nothing to declare.
    private static SizeLimits Interpret(nint hwnd, Size probed)
    {
        var dpi = Native.GetDpiForWindow(hwnd);
        var systemWidth = dpi == 0 ? Native.GetSystemMetrics(Native.SM_CXMINTRACK) : Native.GetSystemMetricsForDpi(Native.SM_CXMINTRACK, dpi);
        return probed.Width <= systemWidth ? default : new SizeLimits(new Size(probed.Width, 0), default);
    }

    private static unsafe bool TryReadFrame(nint hwnd, out Rect frame)
    {
        Native.RECT value = default;
        var hr = Native.DwmGetWindowAttribute(
            hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, &value, (uint)sizeof(Native.RECT));
        frame = value.ToRect();
        return Native.Succeeded(hr) && !frame.IsEmpty;
    }
}

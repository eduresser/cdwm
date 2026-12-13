using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Windows;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

// Other processes' WM_GETMINMAXINFO cannot be sent across processes, but a synchronous 1x1 SetWindowPos makes
// Windows apply it at once: the frame right after is the app's minimum. The window is put back before returning.
public sealed class MinimumProbe
{
    private const uint ProbeFlags = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER;
    private const uint PingTimeoutMs = 100;

    private readonly Action<string> _log;
    private readonly object _gate = new();
    private readonly Dictionary<WindowId, SizeLimits?> _results = [];
    private readonly HashSet<WindowId> _awaitingUncloak = [];

    public MinimumProbe(Action<string>? log = null) => _log = log ?? (_ => { });

    public SizeLimits? Known(WindowId id)
    {
        lock (_gate)
            return _results.TryGetValue(id, out var limits) ? limits : null;
    }

    // A window shown cloaked (Store apps launching) is probed when it is uncloaked instead.
    public WindowSnapshot FirstSeen(WindowSnapshot snapshot, bool waitForUncloak)
    {
        lock (_gate)
        {
            if (_results.ContainsKey(snapshot.Id))
                return snapshot;
            if (snapshot.Cloak != CloakState.None)
            {
                if (waitForUncloak)
                    _awaitingUncloak.Add(snapshot.Id);
                return snapshot;
            }
        }

        return Probe(snapshot);
    }

    public WindowSnapshot Uncloaked(WindowSnapshot snapshot)
    {
        lock (_gate)
        {
            if (snapshot.Cloak != CloakState.None || !_awaitingUncloak.Remove(snapshot.Id))
                return snapshot;
        }

        return Probe(snapshot);
    }

    public void Forget(WindowId id)
    {
        lock (_gate)
        {
            _results.Remove(id);
            _awaitingUncloak.Remove(id);
        }
    }

    private WindowSnapshot Probe(WindowSnapshot snapshot)
    {
        SizeLimits? limits = null;
        try
        {
            if (Eligible(snapshot))
                limits = Measure((nint)snapshot.Id.Value, snapshot);
        }
        catch (Exception ex)
        {
            _log($"minimum probe of window {snapshot.Id} ({snapshot.ProcessName}, {snapshot.ClassName}) failed ({ex.GetType().Name}: {ex.Message})");
        }

        lock (_gate)
            _results[snapshot.Id] = limits;
        return limits is null ? snapshot : snapshot with { DeclaredLimits = limits };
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

    private SizeLimits? Measure(nint hwnd, WindowSnapshot s)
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
        var outer = original.ToRect();
        if (!Native.SetWindowPos(hwnd, 0, outer.X, outer.Y, 1, 1, ProbeFlags))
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

    private static SizeLimits? Interpret(nint hwnd, Size probed)
    {
        var dpi = Native.GetDpiForWindow(hwnd);
        var systemWidth = dpi == 0 ? Native.GetSystemMetrics(Native.SM_CXMINTRACK) : Native.GetSystemMetricsForDpi(Native.SM_CXMINTRACK, dpi);
        var systemHeight = dpi == 0 ? Native.GetSystemMetrics(Native.SM_CYMINTRACK) : Native.GetSystemMetricsForDpi(Native.SM_CYMINTRACK, dpi);
        if (probed.Width <= systemWidth && probed.Height <= systemHeight)
            return null;
        return new SizeLimits(probed, default);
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

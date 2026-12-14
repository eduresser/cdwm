using System.Runtime.CompilerServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Core.Windows;
using Cdwm.Platform.Windows.Events;
using Cdwm.Platform.Windows.Interop;
using Cdwm.Platform.Windows.VirtualDesktops;
using Cdwm.Platform.Windows.Windowing;

namespace Cdwm.Platform.Windows.Hosting;

// Runs on the manager's thread: raw hook events become core events, with snapshots read only now and every
// handle re-validated, because the hook callback must return at once and the window may be gone already.
internal sealed class EventTranslator
{
    private const string Area = "events";
    private static readonly TimeSpan DesktopLookupTimeout = TimeSpan.FromMilliseconds(500);


    private readonly WindowSnapshotReader _reader;
    private readonly MinimumProbe _minimums;
    private readonly VirtualDesktopService _desktops;
    private readonly Func<WindowId, bool> _isTracked;
    private readonly Func<WindowId, bool> _isManaged;
    private readonly Action _foregroundChanged;
    private readonly Action<CoreEvent> _lateDesktop;
    private readonly bool _disableOpenAnimation;
    private readonly ILog _log;
    private readonly Dictionary<WindowId, Shape> _shapes = [];
    private readonly HashSet<(RawEventKind, WindowId)> _seen = [];

    private WindowId? _dragged;

    public EventTranslator(
        WindowSnapshotReader reader,
        MinimumProbe minimums,
        VirtualDesktopService desktops,
        Func<WindowId, bool> isTracked,
        Func<WindowId, bool> isManaged,
        Action foregroundChanged,
        Action<CoreEvent> lateDesktop,
        bool disableOpenAnimation,
        ILog log)
    {
        _reader = reader;
        _minimums = minimums;
        _desktops = desktops;
        _isTracked = isTracked;
        _isManaged = isManaged;
        _foregroundChanged = foregroundChanged;
        _lateDesktop = lateDesktop;
        _disableOpenAnimation = disableOpenAnimation;
        _log = log;
    }

    // Windows has no maximize event: a location change whose zoomed/full-screen state differs is one.
    private readonly record struct Shape(bool Maximized, bool Fullscreen);

    // Keeps only the latest location and name change per window; the order of everything else is untouched.
    public void Coalesce(List<RawEvent> batch)
    {
        _seen.Clear();
        var keep = new bool[batch.Count];
        var kept = 0;
        for (var i = batch.Count - 1; i >= 0; i--)
        {
            var e = batch[i];
            keep[i] = e.Kind is not (RawEventKind.LocationChange or RawEventKind.NameChange) || _seen.Add((e.Kind, e.Window));
            if (keep[i])
                kept++;
        }

        if (kept == batch.Count)
            return;

        var write = 0;
        for (var read = 0; read < batch.Count; read++)
        {
            if (keep[read])
                batch[write++] = batch[read];
        }

        batch.RemoveRange(write, batch.Count - write);
    }

    public void Remember(WindowSnapshot snapshot) =>
        _shapes[snapshot.Id] = new Shape(snapshot.IsMaximized, WindowClassifier.IsFullscreen(snapshot));

    public void Translate(in RawEvent raw, List<CoreEvent> output)
    {
        try
        {
            TranslateCore(raw, output);
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"translating {raw.Kind} for window {raw.Window} failed", ex);
        }
    }

    private void TranslateCore(in RawEvent raw, List<CoreEvent> output)
    {
        var window = raw.Window;
        switch (raw.Kind)
        {
            case RawEventKind.Foreground:
                _foregroundChanged();
                output.Add(new ForegroundChanged(ReadAlive(window)));
                break;
            case RawEventKind.MoveSizeStart:
                _dragged = window;
                output.Add(new MoveSizeStarted(window));
                break;
            case RawEventKind.MoveSizeEnd:
                if (_dragged == window)
                    _dragged = null;
                output.Add(new MoveSizeEnded(window));
                break;
            case RawEventKind.MinimizeStart:
                if (_isTracked(window))
                    output.Add(new MinimizeStarted(window));
                break;
            case RawEventKind.MinimizeEnd:
                if (ReadTopLevel(window) is { } restored)
                    output.Add(new MinimizeEnded(restored, DesktopOf(restored)));
                break;
            case RawEventKind.Create:
                if (_disableOpenAnimation)
                    DisableOpenAnimation(window);
                break;
            case RawEventKind.Destroy:
                _shapes.Remove(window);
                _minimums.Forget(window);
                if (_dragged == window)
                    _dragged = null;
                if (_isTracked(window))
                    output.Add(new WindowDestroyed(window));
                break;
            case RawEventKind.Show:
                if (ReadTopLevel(window) is { } shown)
                    output.Add(new WindowShown(shown, CheckDesktopLater(shown)));
                break;
            case RawEventKind.Hide:
                if (_isTracked(window))
                    output.Add(new WindowHidden(window));
                break;
            case RawEventKind.LocationChange:
                TranslateLocation(window, output);
                break;
            // A managed window's title says nothing about its desktop; a window still unmanaged may be taken in now.
            case RawEventKind.NameChange:
                if (_isTracked(window) && ReadTopLevel(window) is { } renamed)
                    output.Add(new TitleChanged(renamed, _isManaged(window) ? null : CheckDesktopLater(renamed)));
                break;
            case RawEventKind.Cloaked:
                if (_isTracked(window) && ReadTopLevel(window) is { } cloaked)
                    output.Add(new CloakChanged(cloaked, CheckDesktopLater(cloaked)));
                break;
            case RawEventKind.Uncloaked:
                if (ReadTopLevel(window) is { } uncloaked)
                    output.Add(new CloakChanged(uncloaked, CheckDesktopLater(uncloaked)));
                break;
        }
    }

    private void TranslateLocation(WindowId window, List<CoreEvent> output)
    {
        var hwnd = (nint)window.Value;
        if (!_isTracked(window) || !Native.IsWindow(hwnd) || !TryReadFrame(hwnd, out var frame))
            return;

        var shape = ReadShape(hwnd, frame);
        if (!_shapes.TryGetValue(window, out var known))
        {
            _shapes[window] = shape;
        }
        else if (shape != known && _reader.Read(window) is { } snapshot)
        {
            Remember(snapshot);
            if (_shapes[window] != known)
                output.Add(new MaximizeChanged(snapshot));
        }

        output.Add(new LocationChanged(window, frame));
        if (_dragged == window && Native.GetCursorPos(out var cursor))
            output.Add(new DragMoved(window, cursor.ToPoint()));
    }

    // Experiment: whether Windows lets another process turn off a window's open animation, and whether the creation
    // event arrives before the window is on screen. Both answers are logged for every captioned top-level window.
    private unsafe void DisableOpenAnimation(WindowId window)
    {
        var hwnd = (nint)window.Value;
        if (!Native.IsWindow(hwnd) || Native.GetAncestor(hwnd, Native.GA_ROOT) != hwnd)
            return;
        if (_reader.Read(window) is not { } created || !created.Style.HasFlag(WindowStyles.Caption))
            return;

        var disabled = 1;
        var hr = Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_TRANSITIONS_FORCEDISABLED, &disabled, sizeof(int));
        var outcome = Native.Succeeded(hr) ? "disabled" : $"not disabled (0x{hr:X8})";
        var visible = created.Style.HasFlag(WindowStyles.Visible) ? "already visible" : "not visible yet";
        _log.Info(Area, $"open animation of window {window} ({created.ProcessName}, {created.ClassName}) {outcome}, {visible}");
    }

    private WindowSnapshot? ReadAlive(WindowId window) =>
        Native.IsWindow((nint)window.Value) ? Remembered(_reader.Read(window)) : null;

    // Child windows raise the same object events; only top-level windows can ever be managed.
    private WindowSnapshot? ReadTopLevel(WindowId window)
    {
        var hwnd = (nint)window.Value;
        if (!Native.IsWindow(hwnd) || Native.GetAncestor(hwnd, Native.GA_ROOT) != hwnd)
            return null;
        return _reader.Read(window) is { IsTopLevel: true } snapshot ? Remembered(snapshot) : null;
    }

    private WindowSnapshot? Remembered(WindowSnapshot? snapshot)
    {
        if (snapshot is not null)
            Remember(snapshot);
        return snapshot;
    }

    // A window being shown opens on the desktop on screen: it is managed there at once. Explorer's answer only arrives
    // later (slowly while several windows are being created) and moves it if the window lives elsewhere, as one an
    // app shows again on another desktop does.
    private Guid? CheckDesktopLater(WindowSnapshot snapshot)
    {
        if (snapshot.IsOwnProcess)
            return null;
        try
        {
            ReportWhenRead(snapshot.Id, _desktops.GetWindowDesktopIdAsync(snapshot.Id));
        }
        catch (Exception ex)
        {
            _log.Warn(Area, $"desktop of window {snapshot.Id} unknown ({ex.GetType().Name}: 0x{ex.HResult:X8})");
        }

        return null;
    }

    private Guid? DesktopOf(WindowSnapshot snapshot)
    {
        if (snapshot.IsOwnProcess)
            return null;
        try
        {
            var lookup = _desktops.GetWindowDesktopIdAsync(snapshot.Id);
            if (lookup.Wait(DesktopLookupTimeout))
                return lookup.Result;
            _log.Warn(Area, $"desktop of window {snapshot.Id} ({snapshot.ProcessName}, {snapshot.ClassName}) not read in time");
            return null;
        }
        catch (Exception ex)
        {
            _log.Warn(Area, $"desktop of window {snapshot.Id} unknown ({ex.GetType().Name}: 0x{ex.HResult:X8})");
            return null;
        }
    }

    // Moving it is a no-op for the manager when the answer is the desktop it was already put on.
    private void ReportWhenRead(WindowId window, Task<Guid?> lookup) =>
        lookup.ContinueWith(
            task =>
            {
                if (task.IsCompletedSuccessfully && task.Result is { } desktop)
                    _lateDesktop(new WindowDesktopChanged(window, desktop));
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    // Same test as the classifier's full-screen rule, from the few reads a location change can afford.
    private static Shape ReadShape(nint hwnd, Rect frame)
    {
        var style = (WindowStyles)(uint)Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE);
        var fullscreen = !style.HasFlag(WindowStyles.Caption)
            && TryReadMonitor(hwnd, out var bounds)
            && frame.Inset(-1).Contains(bounds);
        return new Shape(Native.IsZoomed(hwnd), fullscreen);
    }

    private static unsafe bool TryReadFrame(nint hwnd, out Rect frame)
    {
        Native.RECT value = default;
        var hr = Native.DwmGetWindowAttribute(
            hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, &value, (uint)sizeof(Native.RECT));
        frame = value.ToRect();
        return Native.Succeeded(hr) && !frame.IsEmpty;
    }

    private static bool TryReadMonitor(nint hwnd, out Rect bounds)
    {
        bounds = default;
        var monitor = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
        if (monitor == 0)
            return false;
        var info = new Native.MONITORINFO { cbSize = (uint)Unsafe.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfoW(monitor, ref info))
            return false;
        bounds = info.rcMonitor.ToRect();
        return true;
    }
}

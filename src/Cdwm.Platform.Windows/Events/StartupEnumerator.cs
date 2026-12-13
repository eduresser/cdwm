using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Core.Windows;
using Cdwm.Core.Workspaces;
using Cdwm.Platform.Windows.Interop;
using Cdwm.Platform.Windows.VirtualDesktops;
using Cdwm.Platform.Windows.Windowing;

namespace Cdwm.Platform.Windows.Events;

// Builds the start-up event from the windows already open. The desktop service must already be started.
public sealed class StartupEnumerator
{
    private const string Area = "startup";
    private static readonly DesktopLayout NoLayout = new(Array.Empty<DesktopInfo>(), -1);

    private readonly WindowSnapshotReader _reader;
    private readonly MinimumProbe? _minimums;
    private readonly Func<WindowSnapshot, bool> _wouldManage;
    private readonly VirtualDesktopService _desktops;
    private readonly Func<IReadOnlyList<MonitorInfo>> _readMonitors;
    private readonly ILog _log;

    public StartupEnumerator(
        WindowSnapshotReader reader,
        VirtualDesktopService desktops,
        Func<IReadOnlyList<MonitorInfo>> readMonitors,
        ILog log,
        MinimumProbe? minimums = null,
        Func<WindowSnapshot, bool>? wouldManage = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(desktops);
        ArgumentNullException.ThrowIfNull(readMonitors);
        ArgumentNullException.ThrowIfNull(log);
        _reader = reader;
        _desktops = desktops;
        _readMonitors = readMonitors;
        _log = log;
        _minimums = minimums;
        _wouldManage = wouldManage ?? (_ => true);
    }

    // Only the start-up enumeration probes minimums: a reconcile sees windows that are already placed.
    public async Task<Startup> EnumerateAsync(bool probeMinimums = false)
    {
        var bottomToTop = ReadVisibleWindows(probeMinimums);
        bottomToTop.Reverse();

        var desktopOf = new Dictionary<WindowId, Guid>(bottomToTop.Count);
        foreach (var window in bottomToTop)
        {
            if (await DesktopOfAsync(window.Id).ConfigureAwait(false) is { } desktop)
                desktopOf[window.Id] = desktop;
        }

        return new Startup(
            bottomToTop,
            ReadForeground(),
            desktopOf,
            ReadMonitors(),
            await ReadLayoutAsync().ConfigureAwait(false),
            _desktops.Capabilities);
    }

    // Top to bottom, as EnumWindows lists them. Invisible windows are never managed, so they are skipped here.
    private List<WindowSnapshot> ReadVisibleWindows(bool probeMinimums)
    {
        var snapshots = new List<WindowSnapshot>();
        foreach (var hwnd in EnumerateTopLevel())
        {
            if (_reader.Read(new WindowId(hwnd)) is { } snapshot && snapshot.Style.HasFlag(WindowStyles.Visible))
                snapshots.Add(probeMinimums ? Probe(snapshot) : snapshot);
        }

        return snapshots;
    }

    // Windows on other desktops are cloaked and already placed when they come back: they learn from refusals.
    private WindowSnapshot Probe(WindowSnapshot snapshot) =>
        _minimums is not null && _wouldManage(snapshot) ? _minimums.FirstSeen(snapshot, waitForUncloak: false) : snapshot;

    private unsafe List<nint> EnumerateTopLevel()
    {
        var handles = new List<nint>();
        var handle = GCHandle.Alloc(handles);
        try
        {
            if (!Native.EnumWindows(&CollectWindow, GCHandle.ToIntPtr(handle)))
                _log.Warn(Area, $"window enumeration stopped early (error {Marshal.GetLastPInvokeError()}, {handles.Count} listed)");
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"window enumeration failed ({handles.Count} listed)", ex);
        }
        finally
        {
            handle.Free();
        }

        return handles;
    }

    [UnmanagedCallersOnly]
    private static int CollectWindow(nint hwnd, nint state)
    {
        try
        {
            if (GCHandle.FromIntPtr(state).Target is List<nint> handles)
                handles.Add(hwnd);
            return 1;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private async Task<Guid?> DesktopOfAsync(WindowId window)
    {
        try
        {
            return await _desktops.GetWindowDesktopIdAsync(window).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn(Area, $"desktop of window {window} unknown ({ex.GetType().Name}: 0x{ex.HResult:X8})");
            return null;
        }
    }

    private static WindowId? ReadForeground()
    {
        var hwnd = Native.GetForegroundWindow();
        return hwnd == 0 ? null : new WindowId(hwnd);
    }

    private IReadOnlyList<MonitorInfo> ReadMonitors()
    {
        try
        {
            return _readMonitors();
        }
        catch (Exception ex)
        {
            _log.Error(Area, "reading monitors failed", ex);
            return Array.Empty<MonitorInfo>();
        }
    }

    private async Task<DesktopLayout> ReadLayoutAsync()
    {
        try
        {
            return await _desktops.PollAsync().ConfigureAwait(false) ?? NoLayout;
        }
        catch (Exception ex)
        {
            _log.Warn(Area, $"desktop layout unknown ({ex.GetType().Name}: 0x{ex.HResult:X8})");
            return NoLayout;
        }
    }
}

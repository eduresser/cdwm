using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

// Physical pixels (the process is per-monitor DPI aware). The id is the monitor's device interface path, which
// survives reconnects and port changes better than the \\.\DISPLAYn name it falls back to.
public sealed class MonitorService
{
    private const string Area = "monitors";
    private const uint DefaultDpi = 96;

    private readonly ILog _log;

    public MonitorService(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public IReadOnlyList<MonitorInfo> Read()
    {
        var monitors = new List<MonitorInfo>();
        foreach (var handle in EnumerateHandles())
        {
            try
            {
                if (ReadMonitor(handle) is { } monitor)
                    monitors.Add(monitor);
            }
            catch (Exception ex)
            {
                _log.Error(Area, $"reading monitor 0x{handle:X} failed", ex);
            }
        }

        return DistinctIds(monitors);
    }

    private unsafe List<nint> EnumerateHandles()
    {
        var handles = new List<nint>();
        var state = GCHandle.Alloc(handles);
        try
        {
            if (!Native.EnumDisplayMonitors(0, 0, &CollectMonitor, GCHandle.ToIntPtr(state)))
                _log.Warn(Area, $"monitor enumeration stopped early ({handles.Count} listed)");
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"monitor enumeration failed ({handles.Count} listed)", ex);
        }
        finally
        {
            state.Free();
        }

        return handles;
    }

    [UnmanagedCallersOnly]
    private static unsafe int CollectMonitor(nint monitor, nint hdc, Native.RECT* bounds, nint state)
    {
        try
        {
            if (GCHandle.FromIntPtr(state).Target is List<nint> handles)
                handles.Add(monitor);
            return 1;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private unsafe MonitorInfo? ReadMonitor(nint handle)
    {
        var info = new Native.MONITORINFOEXW { cbSize = (uint)sizeof(Native.MONITORINFOEXW) };
        if (!Native.GetMonitorInfoExW(handle, &info))
        {
            _log.Warn(Area, $"monitor 0x{handle:X} info unavailable (error {Marshal.GetLastPInvokeError()})");
            return null;
        }

        var deviceName = Terminated(info.szDevice, Native.CCHDEVICENAME);
        return new MonitorInfo(
            InterfacePathOf(deviceName) ?? deviceName,
            info.rcMonitor.ToRect(),
            info.rcWork.ToRect(),
            (int)DpiOf(handle),
            (info.dwFlags & Native.MONITORINFOF_PRIMARY) != 0);
    }

    // The adapter name lists its monitors; the first active one with an interface path is this display's monitor.
    private static unsafe string? InterfacePathOf(string adapterName)
    {
        if (adapterName.Length == 0)
            return null;

        fixed (char* adapter = adapterName)
        {
            for (uint index = 0; ; index++)
            {
                var device = new Native.DISPLAY_DEVICEW { cb = (uint)sizeof(Native.DISPLAY_DEVICEW) };
                if (!Native.EnumDisplayDevicesW(adapter, index, &device, Native.EDD_GET_DEVICE_INTERFACE_NAME))
                    return null;
                if ((device.StateFlags & Native.DISPLAY_DEVICE_ACTIVE) == 0)
                    continue;

                var path = Terminated(device.DeviceID, 128);
                if (path.Length > 0)
                    return path;
            }
        }
    }

    private static unsafe string Terminated(char* buffer, int capacity)
    {
        var length = new ReadOnlySpan<char>(buffer, capacity).IndexOf('\0');
        return new string(buffer, 0, length < 0 ? capacity : length);
    }

    private static uint DpiOf(nint handle) =>
        Native.Succeeded(Native.GetDpiForMonitor(handle, Native.MDT_EFFECTIVE_DPI, out var dpiX, out _)) && dpiX != 0
            ? dpiX
            : DefaultDpi;

    // Spaces are keyed by monitor id, so two monitors must never share one (a cloned panel reports the same path).
    private IReadOnlyList<MonitorInfo> DistinctIds(List<MonitorInfo> monitors)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < monitors.Count; i++)
        {
            var monitor = monitors[i];
            if (seen.Add(monitor.Id))
                continue;

            var unique = $"{monitor.Id}#{monitor.Bounds.X},{monitor.Bounds.Y}";
            _log.Warn(Area, $"duplicate monitor id at {monitor.Bounds.X},{monitor.Bounds.Y}; using a position suffix");
            seen.Add(unique);
            monitors[i] = monitor with { Id = unique };
        }

        return monitors;
    }
}

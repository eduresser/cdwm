using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Windows;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

// Attribute reads only: nothing here sends a message to the window, so a hung app cannot stall the caller.
public sealed class WindowSnapshotReader
{
    private const string StoreFrameClass = "ApplicationFrameWindow";
    private const string StoreFrameHost = "ApplicationFrameHost.exe";
    private const string StoreCoreWindowClass = "Windows.UI.Core.CoreWindow";
    private const int Windows11FirstBuild = 22000;

    private static readonly bool HasCornerPreference = Environment.OSVersion.Version.Build >= Windows11FirstBuild;

    private readonly uint _ownProcessId;
    private readonly string _ownProcessName;
    private readonly Action<string> _log;
    private readonly MinimumProbe? _minimums;

    public WindowSnapshotReader(Action<string>? log = null, MinimumProbe? minimums = null)
    {
        _minimums = minimums;
        _ownProcessId = (uint)Environment.ProcessId;
        _ownProcessName = Path.GetFileName(Environment.ProcessPath) ?? "cdwm.exe";
        _log = log ?? (_ => { });
    }

    public WindowSnapshot? Read(WindowId id)
    {
        var hwnd = (nint)id.Value;
        try
        {
            return ReadCore(hwnd, id);
        }
        catch (Exception ex)
        {
            _log($"snapshot: reading window {id} failed ({ex.GetType().Name}: {ex.Message})");
            return null;
        }
    }

    private WindowSnapshot? ReadCore(nint hwnd, WindowId id)
    {
        if (hwnd == 0 || !Native.IsWindow(hwnd))
            return null;

        var className = ReadClassName(hwnd);
        if (className is null)
            return null;

        if (Native.GetWindowThreadProcessId(hwnd, out var processId) == 0 || processId == 0)
            return null;

        if (!TryReadLong(hwnd, Native.GWL_STYLE, out var style)
            || !TryReadLong(hwnd, Native.GWL_EXSTYLE, out var exStyle))
            return null;

        if (!TryReadCloak(hwnd, out var cloak)
            || !TryReadFrame(hwnd, out var frame)
            || !TryReadMonitor(hwnd, out var monitor))
            return null;

        var owner = Native.GetWindow(hwnd, Native.GW_OWNER);
        var isTopLevel = Native.GetAncestor(hwnd, Native.GA_ROOT) == hwnd;
        var isOwn = processId == _ownProcessId;

        string processName;
        bool? elevated;
        string title;
        if (isOwn)
        {
            // Reading our own titles would send WM_GETTEXT to our UI thread; own windows are ignored anyway.
            processName = _ownProcessName;
            elevated = ElevationProbe.IsCdwmElevated;
            title = string.Empty;
        }
        else
        {
            if (!TryReadProcess(processId, out processName, out elevated))
                return null;
            title = ReadTitle(hwnd);
        }

        var hosted = className == StoreFrameClass
                     && string.Equals(processName, StoreFrameHost, StringComparison.OrdinalIgnoreCase)
            ? ReadHostedProcessName(hwnd, processId)
            : null;

        return new WindowSnapshot(
            id,
            className,
            processName,
            hosted,
            title,
            (WindowStyles)unchecked((uint)style),
            (WindowExStyles)unchecked((uint)exStyle),
            owner == 0 ? null : new WindowId(owner),
            isTopLevel,
            (CloakState)cloak,
            Native.IsIconic(hwnd),
            Native.IsZoomed(hwnd),
            frame,
            monitor,
            _minimums?.Known(id) ?? _minimums?.KnownForKind(hwnd, processName, className, hosted),
            elevated,
            isOwn,
            ReadCorner(hwnd));
    }

    // Tab bar labels only: titles never reach the log.
    public static string TitleOf(WindowId id) => ReadTitle((nint)id.Value);

    private static unsafe string? ReadClassName(nint hwnd)
    {
        var buffer = stackalloc char[Native.MaxClassName];
        var length = Native.GetClassNameW(hwnd, buffer, Native.MaxClassName);
        return length <= 0 ? null : new string(buffer, 0, length);
    }

    private static unsafe string ReadTitle(nint hwnd)
    {
        var buffer = stackalloc char[Native.MaxTitle];
        var length = Native.GetWindowTextW(hwnd, buffer, Native.MaxTitle);
        return length <= 0 ? string.Empty : new string(buffer, 0, length);
    }

    private static bool TryReadLong(nint hwnd, int index, out nint value)
    {
        value = Native.GetWindowLongPtr(hwnd, index);
        return value != 0 || Marshal.GetLastPInvokeError() == Native.ERROR_SUCCESS;
    }

    private static unsafe bool TryReadCloak(nint hwnd, out uint cloak)
    {
        uint value = 0;
        var hr = Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CLOAKED, &value, sizeof(uint));
        cloak = value;
        return Native.Succeeded(hr);
    }

    private static unsafe CornerStyle ReadCorner(nint hwnd)
    {
        if (!HasCornerPreference)
            return CornerStyle.Default;
        var value = 0;
        var hr = Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, &value, sizeof(int));
        return Native.Succeeded(hr) && Enum.IsDefined((CornerStyle)value) ? (CornerStyle)value : CornerStyle.Default;
    }

    private static unsafe bool TryReadFrame(nint hwnd, out Rect frame)
    {
        Native.RECT value = default;
        var hr = Native.DwmGetWindowAttribute(
            hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, &value, (uint)sizeof(Native.RECT));
        frame = value.ToRect();
        return Native.Succeeded(hr);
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

    private static bool TryReadProcess(uint processId, out string processName, out bool? elevated)
    {
        processName = string.Empty;
        elevated = null;
        var process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0)
            return false;
        try
        {
            var name = ReadImageFileName(process);
            if (name is null)
                return false;
            processName = name;
            elevated = ElevationProbe.IsElevated(process);
            return true;
        }
        finally
        {
            Native.CloseHandle(process);
        }
    }

    private static unsafe string? ReadImageFileName(nint process)
    {
        var buffer = stackalloc char[Native.MaxImagePath];
        var size = (uint)Native.MaxImagePath;
        if (!Native.QueryFullProcessImageNameW(process, 0, buffer, ref size) || size == 0)
            return null;
        var name = Path.GetFileName(new string(buffer, 0, (int)size));
        return name.Length == 0 ? null : name;
    }

    // The hosted app's CoreWindow may not exist yet while a Store app launches; that is not a read failure.
    private static unsafe string? ReadHostedProcessName(nint frame, uint frameProcessId)
    {
        var search = new HostedSearch { FrameProcessId = frameProcessId };
        Native.EnumChildWindows(frame, &FindHostedCoreWindow, (nint)(&search));
        if (search.HostedProcessId == 0)
            return null;
        var process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, search.HostedProcessId);
        if (process == 0)
            return null;
        try
        {
            return ReadImageFileName(process);
        }
        finally
        {
            Native.CloseHandle(process);
        }
    }

    private struct HostedSearch
    {
        public uint FrameProcessId;
        public uint HostedProcessId;
    }

    [UnmanagedCallersOnly]
    private static unsafe int FindHostedCoreWindow(nint child, nint state)
    {
        try
        {
            var search = (HostedSearch*)state;
            var buffer = stackalloc char[Native.MaxClassName];
            var length = Native.GetClassNameW(child, buffer, Native.MaxClassName);
            if (length <= 0 || !new ReadOnlySpan<char>(buffer, length).SequenceEqual(StoreCoreWindowClass))
                return 1;
            if (Native.GetWindowThreadProcessId(child, out var pid) == 0 || pid == search->FrameProcessId)
                return 1;
            search->HostedProcessId = pid;
            return 0;
        }
        catch (Exception)
        {
            // An exception must never unwind into user32; stop the enumeration instead.
            return 0;
        }
    }
}

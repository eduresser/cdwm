using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Overlays;

public delegate void OverlayPainter(Span<uint> premultipliedPixels);

// A click-through, never-activated popup painted from a premultiplied 32-bpp DIB. UI thread only.
public sealed class LayeredOverlayWindow : IDisposable
{
    private const string Area = "overlays";
    private const string WindowClassName = "CdwmOverlay";

    [ThreadStatic]
    private static IPublicVirtualDesktopManager? t_desktops;

    private static bool s_classRegistered;

    private readonly ILog _log;
    private readonly bool _aboveAnchor;
    private readonly string _name;
    private nint _hwnd;
    private nint _memoryDc;
    private nint _bitmap;
    private nint _initialBitmap;
    private unsafe void* _bits;
    private int _width;
    private int _height;

    // aboveAnchor: directly above the anchor in z-order instead of directly below it.
    public LayeredOverlayWindow(ILog log, string name, bool aboveAnchor = false)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
        _name = name;
        _aboveAnchor = aboveAnchor;
        _hwnd = Create();
    }

    public WindowId Handle => new(_hwnd);

    public bool IsVisible { get; private set; }

    // painter is null when only the position or z-order changed; the previous bitmap stays.
    public bool Show(Rect rect, WindowId anchor, OverlayPainter? painter)
    {
        if (_hwnd == 0 || rect.Width <= 0 || rect.Height <= 0)
        {
            Hide();
            return false;
        }

        try
        {
            if (painter is not null || rect.Width != _width || rect.Height != _height)
            {
                if (painter is null)
                    throw new InvalidOperationException("The overlay changed size without a new bitmap.");
                if (!Paint(rect, painter))
                {
                    Hide();
                    return false;
                }
            }

            var placed = _aboveAnchor
                ? PlaceAbove(_hwnd, anchor, rect, _log, overOwnWindows: true)
                : PlaceBelow(_hwnd, anchor, rect, _log);
            if (!placed)
            {
                Hide();
                return false;
            }

            IsVisible = true;
            return true;
        }
        catch (ArgumentException ex)
        {
            _log.Warn(Area, $"{_name}: bitmap {rect.Width}x{rect.Height} rejected ({ex.Message}); hidden");
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"{_name}: show at {rect.X},{rect.Y} {rect.Width}x{rect.Height} failed; hidden", ex);
        }

        Hide();
        return false;
    }

    public void Hide()
    {
        if (_hwnd == 0 || !IsVisible)
            return;

        try
        {
            IsVisible = false;
            Native.SetWindowPos(_hwnd, 0, 0, 0, 0, 0,
                Native.SWP_HIDEWINDOW | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER |
                Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"{_name}: hide failed", ex);
        }
    }

    public bool MoveToDesktop(Guid desktopId) => MoveToCurrentDesktop(_hwnd, desktopId, _log);

    // Directly below anchor (never topmost).
    private static bool PlaceBelow(nint hwnd, WindowId anchor, Rect rect, ILog log)
    {
        try
        {
            var flags = Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW | Native.SWP_NOOWNERZORDER;
            var insertAfter = InsertAfter(anchor);
            if (insertAfter is null)
                flags |= Native.SWP_NOZORDER;

            if (Native.SetWindowPos(hwnd, insertAfter ?? 0, rect.X, rect.Y, rect.Width, rect.Height, flags))
                return true;

            log.Warn(Area, $"placing overlay below 0x{anchor.Value:X} failed (error {Marshal.GetLastPInvokeError()})");
        }
        catch (Exception ex)
        {
            log.Error(Area, $"placing overlay below 0x{anchor.Value:X} failed", ex);
        }

        return false;
    }

    // Shared with the tab bar: directly above anchor and below every window that was above it, so those still cover
    // the overlay; never topmost. overOwnWindows also keeps it above CDWM's other windows already sitting on the
    // anchor, so the outline stays over the tab bar.
    public static bool PlaceAbove(nint hwnd, WindowId anchor, Rect rect, ILog log, bool overOwnWindows = false)
    {
        ArgumentNullException.ThrowIfNull(log);
        try
        {
            var flags = Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW | Native.SWP_NOOWNERZORDER;
            var insertAfter = InsertAbove(hwnd, anchor, overOwnWindows);
            if (insertAfter is null)
                flags |= Native.SWP_NOZORDER;

            if (Native.SetWindowPos(hwnd, insertAfter ?? 0, rect.X, rect.Y, rect.Width, rect.Height, flags))
                return true;

            log.Warn(Area, $"placing overlay above 0x{anchor.Value:X} failed (error {Marshal.GetLastPInvokeError()})");
        }
        catch (Exception ex)
        {
            log.Error(Area, $"placing overlay above 0x{anchor.Value:X} failed", ex);
        }

        return false;
    }

    // Shared with the tab bar: hides one of CDWM's own windows without touching activation or z-order.
    public static bool HideWindow(nint hwnd, ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (hwnd == 0)
            return false;

        try
        {
            if (Native.SetWindowPos(hwnd, 0, 0, 0, 0, 0,
                    Native.SWP_HIDEWINDOW | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER |
                    Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER))
                return true;

            log.Warn(Area, $"hiding overlay 0x{hwnd:X} failed (error {Marshal.GetLastPInvokeError()})");
        }
        catch (Exception ex)
        {
            log.Error(Area, $"hiding overlay 0x{hwnd:X} failed", ex);
        }

        return false;
    }

    // Shared with the tab bar: the public desktop API accepts windows of the calling process only.
    public static bool MoveToCurrentDesktop(nint hwnd, Guid desktopId, ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (hwnd == 0 || desktopId == Guid.Empty)
            return false;

        try
        {
            var desktops = t_desktops ??= CreateDesktopManager();
            desktops.MoveWindowToDesktop(hwnd, ref desktopId);
            return true;
        }
        catch (Exception ex)
        {
            t_desktops = null;
            log.Warn(Area, $"moving overlay to desktop {desktopId:D} failed ({ex.GetType().Name}: 0x{ex.HResult:X8})");
            return false;
        }
    }

    public void Dispose()
    {
        try
        {
            if (_hwnd != 0)
                Native.DestroyWindow(_hwnd);
            ReleaseBitmap();
            if (_memoryDc != 0)
                Native.DeleteDC(_memoryDc);
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"{_name}: dispose failed", ex);
        }
        finally
        {
            _hwnd = 0;
            _memoryDc = 0;
            IsVisible = false;
        }
    }

    // Null keeps the current z-order (already right above the anchor, or no valid anchor).
    private static nint? InsertAbove(nint self, WindowId anchor, bool overOwnWindows)
    {
        var target = (nint)anchor.Value;
        if (target == 0 || !Native.IsWindow(target))
            return null;

        var above = Native.GetWindow(target, Native.GW_HWNDPREV);
        while (overOwnWindows && above != 0 && above != self && IsOwnWindow(above))
        {
            target = above;
            above = Native.GetWindow(target, Native.GW_HWNDPREV);
        }

        if (above == self)
            return null;

        // The top of the non-topmost band is right above a topmost anchor's band or right below the topmost ones.
        if (above == 0 || IsTopmost(above) || IsTopmost(target))
            return Native.HWND_TOP;

        // "Insert after" means below: below the window above the anchor is directly above the anchor.
        return above;
    }

    private static bool IsOwnWindow(nint hwnd) =>
        Native.GetWindowThreadProcessId(hwnd, out var processId) != 0 && processId == (uint)Environment.ProcessId;

    private static bool IsTopmost(nint hwnd) =>
        ((long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0;

    private static nint? InsertAfter(WindowId anchor)
    {
        var hwnd = (nint)anchor.Value;
        if (hwnd == 0 || !Native.IsWindow(hwnd))
            return null;

        // Sliding in behind a topmost window would make the overlay topmost too.
        var exStyle = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        return (exStyle & Native.WS_EX_TOPMOST) != 0 ? Native.HWND_TOP : hwnd;
    }

    private static IPublicVirtualDesktopManager CreateDesktopManager()
    {
        var type = Type.GetTypeFromCLSID(new Guid(Native.CLSID_VirtualDesktopManager), throwOnError: true)!;
        return (IPublicVirtualDesktopManager)Activator.CreateInstance(type)!;
    }

    private unsafe bool Paint(Rect rect, OverlayPainter painter)
    {
        if (!EnsureBitmap(rect.Width, rect.Height))
            return false;

        painter(new Span<uint>(_bits, rect.Width * rect.Height));

        var screen = Native.GetDC(0);
        try
        {
            var destination = new Native.POINT { X = rect.X, Y = rect.Y };
            var size = new Native.SIZE { cx = rect.Width, cy = rect.Height };
            var source = new Native.POINT();
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = Native.AC_SRC_ALPHA,
            };
            if (Native.UpdateLayeredWindow(
                    _hwnd, screen, &destination, &size, _memoryDc, &source, 0, &blend, Native.ULW_ALPHA))
                return true;

            _log.Warn(Area, $"{_name}: UpdateLayeredWindow {rect.Width}x{rect.Height} failed (error {Marshal.GetLastPInvokeError()})");
            return false;
        }
        finally
        {
            if (screen != 0)
                Native.ReleaseDC(0, screen);
        }
    }

    private unsafe bool EnsureBitmap(int width, int height)
    {
        if (_bitmap != 0 && width == _width && height == _height)
            return true;

        if (_memoryDc == 0)
        {
            _memoryDc = Native.CreateCompatibleDC(0);
            if (_memoryDc == 0)
            {
                _log.Warn(Area, $"{_name}: CreateCompatibleDC failed (error {Marshal.GetLastPInvokeError()})");
                return false;
            }
        }

        ReleaseBitmap();
        var header = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(Native.BITMAPINFOHEADER),
            biWidth = width,
            biHeight = -height,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = Native.BI_RGB,
        };
        var bitmap = Native.CreateDIBSection(0, header, Native.DIB_RGB_COLORS, out var bits, 0, 0);
        if (bitmap == 0)
        {
            _log.Warn(Area, $"{_name}: CreateDIBSection {width}x{height} failed (error {Marshal.GetLastPInvokeError()})");
            return false;
        }

        var previous = Native.SelectObject(_memoryDc, bitmap);
        if (_initialBitmap == 0)
            _initialBitmap = previous;
        _bitmap = bitmap;
        _bits = bits;
        _width = width;
        _height = height;
        return true;
    }

    private unsafe void ReleaseBitmap()
    {
        if (_bitmap == 0)
            return;

        if (_initialBitmap != 0)
            Native.SelectObject(_memoryDc, _initialBitmap);
        Native.DeleteObject(_bitmap);
        _bitmap = 0;
        _bits = null;
        _width = 0;
        _height = 0;
    }

    private unsafe nint Create()
    {
        try
        {
            var instance = Native.GetModuleHandleNull(0);
            if (!s_classRegistered)
            {
                fixed (char* className = WindowClassName)
                {
                    var windowClass = new Native.WNDCLASSEXW
                    {
                        cbSize = (uint)sizeof(Native.WNDCLASSEXW),
                        lpfnWndProc = &WindowProc,
                        hInstance = instance,
                        lpszClassName = className,
                    };
                    if (Native.RegisterClassExW(in windowClass) == 0 &&
                        Marshal.GetLastPInvokeError() != Native.ERROR_CLASS_ALREADY_EXISTS)
                    {
                        _log.Warn(Area, $"{_name}: window class registration failed (error {Marshal.GetLastPInvokeError()})");
                        return 0;
                    }
                }

                s_classRegistered = true;
            }

            var hwnd = Native.CreateWindowExW(
                Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE,
                WindowClassName, null, Native.WS_POPUP, 0, 0, 0, 0, 0, 0, instance, 0);
            if (hwnd == 0)
                _log.Warn(Area, $"{_name}: window creation failed (error {Marshal.GetLastPInvokeError()})");
            return hwnd;
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"{_name}: window creation failed", ex);
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            switch (msg)
            {
                case Native.WM_NCHITTEST:
                    return Native.HTTRANSPARENT;
                case Native.WM_MOUSEACTIVATE:
                    return Native.MA_NOACTIVATE;
                default:
                    return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
            }
        }
        catch (Exception)
        {
            return 0;
        }
    }
}

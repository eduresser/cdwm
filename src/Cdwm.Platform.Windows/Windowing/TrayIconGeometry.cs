using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

public static class TrayIconGeometry
{
    private const int FallbackIconSize = 16;

    // Physical pixels; false when the icon sits in the overflow or the shell does not answer.
    public static bool TryGetIconRect(nint messageWindow, uint id, Guid guid, out Rect rect)
    {
        rect = default;
        try
        {
            var identifier = new Native.NOTIFYICONIDENTIFIER
            {
                cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONIDENTIFIER>(),
                hWnd = messageWindow,
                uID = id,
                guidItem = guid,
            };
            if (Native.Failed(Native.Shell_NotifyIconGetRect(identifier, out var r)))
                return false;

            rect = r.ToRect();
            return rect.Width > 0 && rect.Height > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static uint DpiOf(nint hwnd)
    {
        try
        {
            var dpi = hwnd != 0 ? Native.GetDpiForWindow(hwnd) : 0;
            return dpi != 0 ? dpi : Native.GetDpiForSystem();
        }
        catch (Exception)
        {
            return Native.USER_DEFAULT_SCREEN_DPI;
        }
    }

    public static int SmallIconSize(uint dpi)
    {
        try
        {
            var size = Native.GetSystemMetricsForDpi(Native.SM_CXSMICON, dpi);
            if (size > 0)
                return size;
        }
        catch (Exception)
        {
        }

        return (int)Math.Round(FallbackIconSize * dpi / (double)Native.USER_DEFAULT_SCREEN_DPI, MidpointRounding.AwayFromZero);
    }

    // Pixels are 0xAARRGGBB premultiplied, top-down rows; the icon wants straight alpha.
    public static unsafe nint CreateIcon(int size, ReadOnlySpan<uint> premultipliedPixels)
    {
        if (size <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), size, "icon size must be positive");
        if (premultipliedPixels.Length < size * size)
            throw new ArgumentException($"expected {size * size} pixels, got {premultipliedPixels.Length}", nameof(premultipliedPixels));

        var header = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(Native.BITMAPINFOHEADER),
            biWidth = size,
            biHeight = -size,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = Native.BI_RGB,
        };
        var color = Native.CreateDIBSection(0, header, Native.DIB_RGB_COLORS, out var bits, 0, 0);
        if (color == 0)
            return 0;

        try
        {
            var target = new Span<uint>(bits, size * size);
            for (var i = 0; i < target.Length; i++)
                target[i] = Unpremultiply(premultipliedPixels[i]);

            var monochrome = Native.CreateBitmap(size, size, 1, 1, 0);
            if (monochrome == 0)
                return 0;
            try
            {
                var info = new Native.ICONINFO { fIcon = 1, hbmMask = monochrome, hbmColor = color };
                return Native.CreateIconIndirect(info);
            }
            finally
            {
                Native.DeleteObject(monochrome);
            }
        }
        finally
        {
            Native.DeleteObject(color);
        }
    }

    public static void DestroyIcon(nint icon)
    {
        if (icon != 0)
            Native.DestroyIcon(icon);
    }

    private static uint Unpremultiply(uint pixel)
    {
        var a = pixel >> 24;
        if (a is 0 or 255)
            return a == 0 ? 0 : pixel;

        uint Channel(int shift) => Math.Min(255u, (((pixel >> shift) & 0xFF) * 255 + a / 2) / a);
        return (a << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }
}

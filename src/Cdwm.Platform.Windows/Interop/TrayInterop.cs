using System.Runtime.InteropServices;

namespace Cdwm.Platform.Windows.Interop;

internal static partial class Native
{
    internal const string Gdi32 = "gdi32.dll";

    internal const uint MSGFLT_ALLOW = 1;
    internal const int SM_CXSMICON = 49;
    internal const uint USER_DEFAULT_SCREEN_DPI = 96;
    internal const uint WM_SETTINGCHANGE = 0x001A;
    internal const uint BI_RGB = 0;
    internal const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    internal struct CHANGEFILTERSTRUCT
    {
        public uint cbSize;
        public uint ExtStatus;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ICONINFO
    {
        public int fIcon;
        public uint xHotspot;
        public uint yHotspot;
        public nint hbmMask;
        public nint hbmColor;
    }

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ChangeWindowMessageFilterEx(
        nint hwnd, uint message, uint action, ref CHANGEFILTERSTRUCT changeFilterStruct);

    [LibraryImport(User32, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterWindowMessageW(string name);

    [LibraryImport(Shell32)]
    internal static partial int Shell_NotifyIconGetRect(in NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

    [LibraryImport(User32)]
    internal static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport(User32)]
    internal static partial uint GetDpiForSystem();

    [LibraryImport(User32)]
    internal static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport(Gdi32, SetLastError = true)]
    internal static unsafe partial nint CreateDIBSection(
        nint hdc, in BITMAPINFOHEADER header, uint usage, out void* bits, nint section, uint offset);

    [LibraryImport(Gdi32, SetLastError = true)]
    internal static partial nint CreateBitmap(int width, int height, uint planes, uint bitCount, nint bits);

    [LibraryImport(Gdi32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteObject(nint gdiObject);

    [LibraryImport(User32, SetLastError = true)]
    internal static partial nint CreateIconIndirect(in ICONINFO iconInfo);

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyIcon(nint icon);
}

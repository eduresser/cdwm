using System.Runtime.InteropServices;

namespace Cdwm.Platform.Windows.Interop;

internal static partial class Native
{
    internal const uint WS_EX_LAYERED = 0x00080000;
    internal const uint WS_EX_TRANSPARENT = 0x00000020;
    internal const long WS_EX_TOPMOST = 0x00000008;

    internal const uint SWP_HIDEWINDOW = 0x0080;

    internal const uint WM_NCHITTEST = 0x0084;
    internal const uint WM_MOUSEACTIVATE = 0x0021;
    internal const nint HTTRANSPARENT = -1;
    internal const nint MA_NOACTIVATE = 3;

    internal const int ERROR_CLASS_ALREADY_EXISTS = 1410;

    internal const uint ULW_ALPHA = 0x00000002;
    internal const byte AC_SRC_OVER = 0x00;
    internal const byte AC_SRC_ALPHA = 0x01;

    internal const string CLSID_VirtualDesktopManager = "AA509086-5CA9-4C25-8F95-589D3C07B48A";
    internal const string IID_PublicVirtualDesktopManager = "A5CD92FF-29BE-454C-8D04-D82879FB3F1B";

    [StructLayout(LayoutKind.Sequential)]
    internal struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool UpdateLayeredWindow(
        nint hwnd, nint hdcDst, POINT* pptDst, SIZE* psize, nint hdcSrc, POINT* pptSrc,
        uint crKey, BLENDFUNCTION* pblend, uint flags);

    [LibraryImport(User32)]
    internal static partial nint GetDC(nint hwnd);

    [LibraryImport(User32)]
    internal static partial int ReleaseDC(nint hwnd, nint hdc);

    [LibraryImport(Gdi32, SetLastError = true)]
    internal static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport(Gdi32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteDC(nint hdc);

    [LibraryImport(Gdi32)]
    internal static partial nint SelectObject(nint hdc, nint gdiObject);
}

// The documented shell interface; only ever used to move CDWM's own windows.
[ComImport]
[Guid(Native.IID_PublicVirtualDesktopManager)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPublicVirtualDesktopManager
{
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsWindowOnCurrentVirtualDesktop(nint topLevelWindow);

    Guid GetWindowDesktopId(nint topLevelWindow);

    void MoveWindowToDesktop(nint topLevelWindow, ref Guid desktopId);
}

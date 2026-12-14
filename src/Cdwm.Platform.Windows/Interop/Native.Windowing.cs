using System.Runtime.InteropServices;

namespace Cdwm.Platform.Windows.Interop;

internal static partial class Native
{
    internal const string Shcore = "shcore.dll";

    internal const int ERROR_ACCESS_DENIED = 5;
    internal const int ERROR_INVALID_WINDOW_HANDLE = 1400;
    internal const uint DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    internal const uint DWMWA_BORDER_COLOR = 34;
    internal const uint DWMWA_COLOR_DEFAULT = 0xFFFFFFFF;

    internal const nint HWND_TOP = 0;

    internal const uint SWP_NOSIZE = 0x0001;
    internal const uint SWP_NOMOVE = 0x0002;
    internal const uint SWP_NOZORDER = 0x0004;
    internal const uint SWP_NOACTIVATE = 0x0010;
    internal const uint SWP_SHOWWINDOW = 0x0040;
    internal const uint SWP_NOCOPYBITS = 0x0100;
    internal const uint SWP_NOOWNERZORDER = 0x0200;
    internal const uint SWP_ASYNCWINDOWPOS = 0x4000;

    internal const int SW_RESTORE = 9;
    internal const int SW_SHOWNOACTIVATE = 4;
    internal const int SW_MAXIMIZE = 3;

    internal const uint WPF_ASYNCWINDOWPLACEMENT = 0x0004;
    internal const uint WM_NULL = 0x0000;
    internal const uint WM_CLOSE = 0x0010;
    internal const uint WM_GETICON = 0x007F;
    internal const nint ICON_SMALL = 0;
    internal const nint ICON_BIG = 1;
    internal const nint ICON_SMALL2 = 2;
    internal const int GCLP_HICON = -14;
    internal const int GCLP_HICONSM = -34;
    internal const uint SMTO_ABORTIFHUNG = 0x0002;
    internal const uint INPUT_MOUSE = 0;

    internal const int SM_CXMINTRACK = 34;

    internal const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

    internal const uint MONITORINFOF_PRIMARY = 0x00000001;
    internal const int MDT_EFFECTIVE_DPI = 0;
    internal const uint EDD_GET_DEVICE_INTERFACE_NAME = 0x00000001;
    internal const uint DISPLAY_DEVICE_ACTIVE = 0x00000001;
    internal const int CCHDEVICENAME = 32;

    [StructLayout(LayoutKind.Sequential)]
    internal struct WINDOWPLACEMENT
    {
        public uint length;
        public uint flags;
        public uint showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct MONITORINFOEXW
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        public fixed char szDevice[CCHDEVICENAME];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct DISPLAY_DEVICEW
    {
        public uint cb;
        public fixed char DeviceName[32];
        public fixed char DeviceString[128];
        public uint StateFlags;
        public fixed char DeviceID[128];
        public fixed char DeviceKey[128];
    }

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(nint hwnd, out RECT rect);

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    internal const uint RDW_INVALIDATE = 0x0001;
    internal const uint RDW_ERASE = 0x0004;
    internal const uint RDW_ALLCHILDREN = 0x0080;
    internal const uint RDW_UPDATENOW = 0x0100;
    internal const uint RDW_FRAME = 0x0400;

    [LibraryImport(User32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RedrawWindow(nint hwnd, nint updateRect, nint updateRegion, uint flags);

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPlacement(nint hwnd, in WINDOWPLACEMENT placement);

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindowAsync(nint hwnd, int command);

    [LibraryImport(User32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(nint hwnd);

    [LibraryImport(User32)]
    internal static partial nint MonitorFromRect(in RECT rect, uint flags);

    [LibraryImport(User32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool EnumDisplayMonitors(
        nint hdc, nint clip, delegate* unmanaged<nint, nint, RECT*, nint, int> callback, nint lParam);

    [LibraryImport(User32, EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool GetMonitorInfoExW(nint monitor, MONITORINFOEXW* info);

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool EnumDisplayDevicesW(char* device, uint deviceIndex, DISPLAY_DEVICEW* info, uint flags);

    [LibraryImport(User32, SetLastError = true)]
    internal static partial nint SendMessageTimeoutW(
        nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeoutMs, out nint result);

    [LibraryImport(User32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsHungAppWindow(nint hwnd);

    [LibraryImport(User32, SetLastError = true)]
    internal static partial nint GetClassLongPtrW(nint hwnd, int index);

    [LibraryImport(Shcore)]
    internal static partial int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);

    [LibraryImport(Dwmapi)]
    internal static partial int DwmFlush();

    [LibraryImport(Dwmapi)]
    internal static unsafe partial int DwmSetWindowAttribute(nint hwnd, uint attribute, void* value, uint size);

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool SystemParametersInfoW(uint action, uint param, void* value, uint winIni);
}

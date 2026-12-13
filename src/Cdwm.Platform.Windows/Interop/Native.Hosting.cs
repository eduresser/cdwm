using System.Runtime.InteropServices;

namespace Cdwm.Platform.Windows.Interop;

internal static partial class Native
{
    internal const int VK_LBUTTON = 0x01;
    internal const int VK_RBUTTON = 0x02;
    internal const int SM_SWAPBUTTON = 23;
    internal const uint ASFW_ANY = unchecked((uint)-1);

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out POINT point);

    [LibraryImport(User32)]
    internal static partial short GetAsyncKeyState(int virtualKey);

    [LibraryImport(User32)]
    internal static partial int GetSystemMetrics(int index);

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AllowSetForegroundWindow(uint processId);
}

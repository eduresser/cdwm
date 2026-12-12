using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;

namespace Cdwm.Platform.Windows.Interop;

internal static partial class Native
{
    internal const string User32 = "user32.dll";
    internal const string Kernel32 = "kernel32.dll";
    internal const string Advapi32 = "advapi32.dll";
    internal const string Dwmapi = "dwmapi.dll";

    internal const int S_OK = 0;
    internal const int ERROR_SUCCESS = 0;
    internal const int ERROR_INSUFFICIENT_BUFFER = 122;
    internal const int MAX_PATH = 260;

    internal static bool Succeeded(int hr) => hr >= 0;

    internal static bool Failed(int hr) => hr < 0;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly Rect ToRect() => Rect.FromEdges(Left, Top, Right, Bottom);

        public static RECT From(Rect r) => new() { Left = r.X, Top = r.Y, Right = r.Right, Bottom = r.Bottom };
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;

        public readonly Point ToPoint() => new(X, Y);
    }

    [LibraryImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint handle);

    [LibraryImport(Kernel32)]
    internal static partial nint GetCurrentProcess();

    [LibraryImport(User32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindow(nint hwnd);
}

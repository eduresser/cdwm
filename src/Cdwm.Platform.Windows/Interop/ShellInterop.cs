using System.Runtime.InteropServices;

namespace Cdwm.Platform.Windows.Interop;

internal static partial class Native
{
    internal const string Shell32 = "shell32.dll";
    internal const string Shlwapi = "shlwapi.dll";

    internal const uint ASSOCF_NONE = 0;
    internal const int ASSOCSTR_EXECUTABLE = 2;

    internal const uint SEE_MASK_NOASYNC = 0x00000100;
    internal const uint SEE_MASK_FLAG_NO_UI = 0x00000400;
    internal const int SW_SHOWNORMAL = 1;

    internal const int CSIDL_DESKTOP = 0;
    internal const int SWC_DESKTOP = 8;
    internal const int SWFO_NEEDDISPATCH = 1;
    internal const uint SVGIO_BACKGROUND = 0;

    internal static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    internal static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    internal static readonly Guid IID_IShellBrowser = new("000214E2-0000-0000-C000-000000000046");
    internal static readonly Guid IID_IDispatch = new("00020400-0000-0000-C000-000000000046");

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SHELLEXECUTEINFOW
    {
        public uint cbSize;
        public uint fMask;
        public nint hwnd;
        public char* lpVerb;
        public char* lpFile;
        public char* lpParameters;
        public char* lpDirectory;
        public int nShow;
        public nint hInstApp;
        public nint lpIDList;
        public char* lpClass;
        public nint hkeyClass;
        public uint dwHotKey;
        public nint hIconOrMonitor;
        public nint hProcess;
    }

    [LibraryImport(Shell32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShellExecuteExW(ref SHELLEXECUTEINFOW info);

    [LibraryImport(Shlwapi, StringMarshalling = StringMarshalling.Utf16)]
    internal static unsafe partial int AssocQueryStringW(
        uint flags, int str, string assoc, string? extra, char* output, ref uint outputLength);
}

[ComImport]
[Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IShellWindows
{
    // get_Count, Item, _NewEnum, Register, RegisterPending, Revoke, OnNavigate, OnActivated.
    void _VtblGap1_8();

    [return: MarshalAs(UnmanagedType.IDispatch)]
    object? FindWindowSW(
        [In, MarshalAs(UnmanagedType.Struct)] ref object location,
        [In, MarshalAs(UnmanagedType.Struct)] ref object? locationRoot,
        int windowClass,
        out int hwnd,
        int options);
}

[ComImport]
[Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IComServiceProvider
{
    [return: MarshalAs(UnmanagedType.Interface)]
    object QueryService(ref Guid service, ref Guid riid);
}

[ComImport]
[Guid("000214E2-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellBrowser
{
    // IOleWindow (2) + InsertMenusSB … SendControlMsg (10).
    void _VtblGap1_12();

    IShellView QueryActiveShellView();
}

[ComImport]
[Guid("000214E3-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellView
{
    // IOleWindow (2) + TranslateAccelerator … SelectItem (10).
    void _VtblGap1_12();

    [return: MarshalAs(UnmanagedType.Interface)]
    object GetItemObject(uint item, ref Guid riid);
}

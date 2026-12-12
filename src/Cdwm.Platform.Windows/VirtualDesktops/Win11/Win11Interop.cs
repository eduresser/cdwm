// Adapted from MScholtes/VirtualDesktop VirtualDesktop11-24H2.cs v1.21 (MIT, see THIRD-PARTY-NOTICES.md).
using System.Runtime.InteropServices;

namespace Cdwm.Platform.Windows.VirtualDesktops.Win11;

// Windows 11 24H2 and later (builds 26100+). After a Windows update breaks these, copy the new ids from upstream here.
internal static class Win11Ids
{
    internal const string CLSID_ImmersiveShell = "C2F03A33-21F5-47FA-B4BB-156362A2F239";
    internal const string CLSID_VirtualDesktopManagerInternal = "C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B";
    internal const string CLSID_VirtualDesktopManager = "AA509086-5CA9-4C25-8F95-589D3C07B48A";

    internal const string IID_IApplicationViewCollection = "1841C6D7-4F9D-42C0-AF41-8747538F10E5";
    internal const string IID_IVirtualDesktop = "3F07F4BE-B107-441A-AF0F-39D82529072C";
    internal const string IID_IVirtualDesktopManagerInternal = "53F5CA0B-158F-4124-900C-057158060B27";
    internal const string IID_IVirtualDesktopManager = "A5CD92FF-29BE-454C-8D04-D82879FB3F1B";
    internal const string IID_IObjectArray = "92CA9DCD-5622-4BBA-A805-5E9F541BD8C9";

    internal const string DesktopNamesKey =
        @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops\Desktops\";
}

// Application views and HSTRINGs are raw pointers: .NET's built-in COM interop marshals neither IInspectable nor
// HSTRING. Members CosmicDWM never calls are kept only to hold their vtable slots.
[ComImport]
[Guid(Win11Ids.IID_IApplicationViewCollection)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IApplicationViewCollection
{
    void GetViews(out IObjectArray array);

    void GetViewsByZOrder(out IObjectArray array);

    void GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out IObjectArray array);

    [PreserveSig]
    int GetViewForHwnd(nint hwnd, out nint view);
}

[ComImport]
[Guid(Win11Ids.IID_IVirtualDesktop)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IVirtualDesktop
{
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsViewVisible(nint view);

    Guid GetId();

    [PreserveSig]
    int GetName(out nint name);
}

[ComImport]
[Guid(Win11Ids.IID_IVirtualDesktopManagerInternal)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IVirtualDesktopManagerInternal
{
    int GetCount();

    void MoveViewToDesktop(nint view, IVirtualDesktop desktop);

    [return: MarshalAs(UnmanagedType.Bool)]
    bool CanViewMoveDesktops(nint view);

    IVirtualDesktop GetCurrentDesktop();

    void GetDesktops(out IObjectArray desktops);

    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);

    void SwitchDesktop(IVirtualDesktop desktop);

    void SwitchDesktopAndMoveForegroundView(IVirtualDesktop desktop);

    IVirtualDesktop CreateDesktop();

    void MoveDesktop(IVirtualDesktop desktop, int index);

    void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);

    IVirtualDesktop FindDesktop(ref Guid desktopId);

    void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop desktop, out IObjectArray include, out IObjectArray exclude);

    void SetDesktopName(IVirtualDesktop desktop, nint name);

    void SetDesktopWallpaper(IVirtualDesktop desktop, nint path);

    void UpdateWallpaperPathForAllDesktops(nint path);

    void CopyDesktopState(nint view0, nint view1);

    void CreateRemoteDesktop(nint path, out IVirtualDesktop desktop);

    void SwitchRemoteDesktop(IVirtualDesktop desktop, nint switchType);

    void SwitchDesktopWithAnimation(IVirtualDesktop desktop);

    void GetLastActiveDesktop(out IVirtualDesktop desktop);

    void WaitForAnimationToComplete();
}

[ComImport]
[Guid(Win11Ids.IID_IVirtualDesktopManager)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IVirtualDesktopManager
{
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsWindowOnCurrentVirtualDesktop(nint topLevelWindow);

    Guid GetWindowDesktopId(nint topLevelWindow);

    void MoveWindowToDesktop(nint topLevelWindow, ref Guid desktopId);
}

[ComImport]
[Guid(Win11Ids.IID_IObjectArray)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IObjectArray
{
    void GetCount(out int count);

    void GetAt(int index, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object obj);
}

internal static unsafe partial class HString
{
    private const string Combase = "combase.dll";

    internal static string? TakeString(nint hstring)
    {
        if (hstring == 0)
            return null;
        try
        {
            var buffer = WindowsGetStringRawBuffer(hstring, out var length);
            return buffer is null || length == 0 ? null : new string(buffer, 0, (int)length);
        }
        finally
        {
            WindowsDeleteString(hstring);
        }
    }

    [LibraryImport(Combase)]
    private static partial char* WindowsGetStringRawBuffer(nint hstring, out uint length);

    [LibraryImport(Combase)]
    private static partial int WindowsDeleteString(nint hstring);
}

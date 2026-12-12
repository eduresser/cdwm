// Adapted from MScholtes/VirtualDesktop VirtualDesktop.cs v1.21 (MIT, see THIRD-PARTY-NOTICES.md).
using System.Runtime.InteropServices;

namespace Cdwm.Platform.Windows.VirtualDesktops.Win10;

// Windows 10 2004–22H2 (builds 19041–19045). After a Windows update breaks these, copy the new ids from upstream here.
internal static class Win10Ids
{
    internal const string CLSID_ImmersiveShell = "C2F03A33-21F5-47FA-B4BB-156362A2F239";
    internal const string CLSID_VirtualDesktopManagerInternal = "C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B";
    internal const string CLSID_VirtualDesktopManager = "AA509086-5CA9-4C25-8F95-589D3C07B48A";

    internal const string IID_IApplicationViewCollection = "1841C6D7-4F9D-42C0-AF41-8747538F10E5";
    internal const string IID_IVirtualDesktop = "FF72FFDD-BE7E-43FC-9C03-AD81681E88E4";
    internal const string IID_IVirtualDesktopManagerInternal = "F31574D6-B682-4CDC-BD56-1827860ABEC6";
    internal const string IID_IVirtualDesktopManager = "A5CD92FF-29BE-454C-8D04-D82879FB3F1B";
    internal const string IID_IObjectArray = "92CA9DCD-5622-4BBA-A805-5E9F541BD8C9";

    internal const string DesktopNamesKey =
        @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops\Desktops\";
}

// Application views are passed as raw IApplicationView pointers: the interface derives from IInspectable, which
// .NET's built-in COM interop no longer marshals, and CosmicDWM only hands views back to Explorer.
[ComImport]
[Guid(Win10Ids.IID_IApplicationViewCollection)]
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
[Guid(Win10Ids.IID_IVirtualDesktop)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IVirtualDesktop
{
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsViewVisible(nint view);

    Guid GetId();
}

[ComImport]
[Guid(Win10Ids.IID_IVirtualDesktopManagerInternal)]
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

    IVirtualDesktop CreateDesktop();

    void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);

    IVirtualDesktop FindDesktop(ref Guid desktopId);
}

[ComImport]
[Guid(Win10Ids.IID_IVirtualDesktopManager)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IVirtualDesktopManager
{
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsWindowOnCurrentVirtualDesktop(nint topLevelWindow);

    Guid GetWindowDesktopId(nint topLevelWindow);

    void MoveWindowToDesktop(nint topLevelWindow, ref Guid desktopId);
}

[ComImport]
[Guid(Win10Ids.IID_IObjectArray)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IObjectArray
{
    void GetCount(out int count);

    void GetAt(int index, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object obj);
}
